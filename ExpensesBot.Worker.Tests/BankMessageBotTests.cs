using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.Worker.Bot;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker.Tests;

/// <summary>The bot end to end with a fake Telegram: a forwarded bank SMS becomes an entry on the card's account.</summary>
public sealed class BankMessageBotTests : IDisposable
{
    private readonly BotHarness _bot = new();

    private ExpensesDbContext Db() => _bot.Db();

    [Fact]
    public async Task AReceiptPhoto_WithAFiscalQr_IsRecordedInOneTap()
    {
        _bot.Telegram.File = ReceiptReaderTests.QrPng("t=20261128T1830&s=1234.50&fn=7380440700000001&i=12345&fp=1234567890&n=1");

        await _bot.ReceiveAsync(new
        {
            update_id = 1,
            message = new
            {
                message_id = 1,
                chat = new { id = BotHarness.UserId },
                from = new { id = BotHarness.UserId, first_name = "Vasya", language_code = "ru" },
                photo = new[] { new { file_id = "small", width = 90, height = 90 }, new { file_id = "big", width = 800, height = 800 } }
            }
        });

        var line = _bot.Telegram.Calls.First(c => c.Method == "sendMessage").Body["text"]!.Value<string>();
        line.Should().Be("🧾 1234.50 RUB · 2026-11-28 18:30");
        var picker = _bot.Telegram.Calls.Last(c => c.Method == "sendMessage");
        picker.Body["text"]!.Value<string>().Should().Contain("Из чека").And.Contain("28.11 18:30");

        var record = picker.Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r)
            .First(b => b["callback_data"]!.Value<string>()!.StartsWith("tx:"))["callback_data"]!.Value<string>();
        await _bot.PressAsync(record!, messageId: 11, question: line);

        await using var db = Db();
        var entry = await db.Transactions.SingleAsync();
        (entry.AmountMinor, entry.Currency, entry.Source).Should().Be((123450L, "RUB", TransactionSource.Receipt));
        entry.OccurredAtUtc.Date.Should().Be(new DateTime(2026, 11, 28));
    }

    [Fact]
    public async Task AnUpdateDeliveredAgain_OrASecondTap_RecordsOnce_AndAnswersTheSame()
    {
        var press = new RecordCallback(TransactionType.Expense, 1500, "AMD").Build();

        await _bot.PressAsync(press, callbackId: "cb-1");
        await _bot.PressAsync(press, callbackId: "cb-1");
        await _bot.PressAsync(press, callbackId: "cb-2");

        await using var db = Db();
        (await db.Transactions.SingleAsync()).AmountMinor.Should().Be(150_000);
        _bot.Telegram.Calls.Where(c => c.Method == "editMessageText").Select(c => c.Body["text"]!.Value<string>())
            .Distinct().Should().ContainSingle();

        await _bot.PressAsync(press, messageId: 12, callbackId: "cb-3");
        (await db.Transactions.CountAsync()).Should().Be(2, "another question is another entry");
    }

    [Fact]
    public async Task SettingAside_CountsAPressOnce_ButTwoPressesTwice()
    {
        await using var db = Db();
        var user = UserFactory.Create(BotHarness.UserId, "Vasya", "ru");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var due = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(10);
        var reserve = new Reserve { UserId = user.Id, Name = "ОСАГО", Currency = "AMD", AmountMinor = 1_000_000, NextDueDate = due, CreatedAtUtc = DateTime.UtcNow };
        db.Reserves.Add(reserve);
        await db.SaveChangesAsync();
        Task<long> Saved() => db.Reserves.AsNoTracking().Select(r => r.SavedMinor).SingleAsync();

        await _bot.PressAsync(BotAccounts.SetAside(reserve.Id), callbackId: "cb-1");
        var once = await Saved();
        await _bot.PressAsync(BotAccounts.SetAside(reserve.Id), callbackId: "cb-1");

        once.Should().BePositive();
        (await Saved()).Should().Be(once);

        await _bot.PressAsync(BotAccounts.SetAside(reserve.Id), callbackId: "cb-2");
        (await Saved()).Should().BeGreaterThan(once);
    }

    [Fact]
    public async Task TheAndroidApp_SignsInThroughTheBot_WithTheCheckCodeShown()
    {
        DeviceLogins.Started started;
        await using (var db = Db())
            started = (await DeviceLogins.StartAsync(db, "Pixel 8", DateTime.UtcNow, default))!;

        await _bot.SendAsync("/start login_" + started.LinkCode);
        var ask = _bot.Telegram.Calls.Last(c => c.Method == "sendMessage");
        ask.Body["text"]!.Value<string>().Should().Contain("Pixel 8").And.Contain(started.CheckCode);
        var approve = ask.Body["reply_markup"]!["inline_keyboard"]![0]![0]!["callback_data"]!.Value<string>();

        await _bot.PressAsync(approve!, messageId: 5);
        _bot.Telegram.Calls.Last(c => c.Method == "editMessageText").Body["text"]!.Value<string>().Should().Contain("Вход на «Pixel 8» выполнен");

        await using (var db = Db())
        {
            var poll = await DeviceLogins.PollAsync(db, started.PollSecret, DateTime.UtcNow, default);
            poll.State.Should().Be(DeviceLogins.PollState.Approved);
            (await db.ApiTokens.SingleAsync()).IsDevice.Should().BeTrue();
        }

        // The same link again: nothing waits any more.
        await _bot.SendAsync("/start login_" + started.LinkCode);
        _bot.Telegram.Calls.Last(c => c.Method == "sendMessage").Body["text"]!.Value<string>().Should().Contain("устарела");
    }

    [Theory]
    [InlineData("dl:42:1", true, 42L, true)]
    [InlineData("dl:42:0", true, 42L, false)]
    [InlineData("dl:42:2", false, 0L, false)]
    [InlineData("dl:x:1", false, 0L, false)]
    public void DeviceLoginButtons_RoundTrip(string data, bool ok, long id, bool approve)
    {
        DeviceLoginHandler.TryParse(data, out var parsedId, out var parsedApprove).Should().Be(ok);
        if (ok)
            (parsedId, parsedApprove).Should().Be((id, approve));
    }

    [Fact]
    public async Task ANewcomer_GetsFirstSteps_AndATipAfterTheFirstEntryOnly()
    {
        await _bot.SendAsync("/start");
        var welcome = _bot.Telegram.Calls.Single(c => c.Method == "sendMessage");
        welcome.Body["text"]!.Value<string>().Should().Contain("1500 кофе").And.Contain("/help");
        welcome.Body["reply_markup"]!.ToString().Should().Contain("web_app");

        for (var i = 0; i < 2; i++)
        {
            await _bot.SendAsync("1500 кофе");
            for (var tap = 0; tap < 3; tap++)
            {
                await using var check = Db();
                if (await check.Transactions.CountAsync() > i)
                    break;

                // The bot asks (the type, then the category): answer with the first choice.
                var asked = _bot.Telegram.Calls.Where(c => c.Body.SelectToken("reply_markup.inline_keyboard") != null).ToList();
                var record = asked[^1].Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r)
                    .First(b => b["callback_data"]?.Value<string>() is { } data && (data.StartsWith("tx:") || data.StartsWith("ty:")));
                await _bot.PressAsync(record["callback_data"]!.Value<string>()!, messageId: 20 + i);
            }
        }

        await using var db = Db();
        (await db.Transactions.CountAsync()).Should().Be(2);
        var tip = await db.OutboxMessages.SingleAsync(m => m.Kind == OutboxKind.Onboarding);
        tip.Text.Should().Contain("Первая запись");
        tip.ButtonScreen.Should().Be("accounts");

        _bot.Telegram.Calls.Clear();
        await _bot.SendAsync("/start");
        _bot.Telegram.Calls.Single(c => c.Method == "sendMessage").Body["text"]!.Value<string>().Should().Contain("/undo", "an old hand gets every command");
    }

    [Fact]
    public async Task AForwardedSms_GoesToTheCardsAccount_InOneTap_AndOffersTheBankBalance()
    {
        await _bot.SendAsync("1 кофе"); // creates the user
        await using (var db = Db())
        {
            var user = await db.Users.SingleAsync();
            db.Accounts.Add(new Account { UserId = user.Id, Name = "Ameria", Currency = "AMD", CardSuffix = "1234", OpeningBalanceMinor = 50_000_00, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        const string sms = "PURCHASE 5,000.00 AMD, CARD ****1234, SAS SUPERMARKET, BALANCE 40,000.00 AMD";
        _bot.Telegram.Calls.Clear();
        await _bot.SendAsync(sms);

        var question = _bot.Telegram.Calls.Single(c => c.Method == "sendMessage");
        question.Body["text"]!.Value<string>().Should().Contain("Из банка").And.Contain("💳 Ameria").And.Contain("5000 AMD").And.Contain("SAS SUPERMARKET");
        var noCategory = question.Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r).Last(b => b["callback_data"]!.Value<string>()!.StartsWith("tx:"));

        // The tap: the bot's question replies to the SMS, so the note and the card are read back from it.
        _bot.Telegram.Calls.Clear();
        await _bot.PressAsync(noCategory["callback_data"]!.Value<string>()!, messageId: 10, question: sms);

        await using (var db = Db())
        {
            var entry = await db.Transactions.SingleAsync(t => t.AmountMinor == 5_000_00);
            entry.Note.Should().Be("SAS SUPERMARKET");
            entry.Source.Should().Be(TransactionSource.BankMessage);
            (await db.Accounts.SingleAsync()).Id.Should().Be(entry.AccountId!.Value);
        }

        var recorded = _bot.Telegram.Calls.Single(c => c.Method == "editMessageText");
        var reconcile = recorded.Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r)
            .Single(b => b["callback_data"]!.Value<string>()!.StartsWith(BotAccounts.BalancePrefix));
        reconcile["text"]!.Value<string>().Should().Contain("40000");

        // The same SMS again is pointed out as already recorded.
        _bot.Telegram.Calls.Clear();
        await _bot.SendAsync(sms);
        _bot.Telegram.Calls.Single(c => c.Method == "sendMessage").Body["text"]!.Value<string>().Should().Contain("уже записано");
    }

    public void Dispose() => _bot.Dispose();
}
