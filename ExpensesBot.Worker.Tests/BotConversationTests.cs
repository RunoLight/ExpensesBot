using System.Net;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.Worker.Bot;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace ExpensesBot.Worker.Tests;

/// <summary>Conversations with the whole bot: what the user sends and presses, what they see, what is saved.</summary>
public sealed class BotConversationTests : IDisposable
{
    private readonly BotHarness _bot = new();

    [Theory]
    [InlineData("/help", "/undo")]
    [InlineData("/expenses", "Откройте приложение")]
    [InlineData("/income", "доход")]
    [InlineData("/capital", "апитал")]
    [InlineData("/reconcile", "верк")]
    [InlineData("/сверка", "верк")]
    [InlineData("/report", "нет данных")]
    [InlineData("/undo", "нечего отменять")]
    [InlineData("/account", "Счетов пока нет")]
    [InlineData("/split", "траты пока не делятся")]
    [InlineData("/reserves", "Резервов пока нет")]
    [InlineData("/wallet", "общих кошельков пока нет")]
    [InlineData("/WALLET@ExpensesBot", "общих кошельков пока нет")]
    public async Task ACommand_AnswersSomeoneWithNothingRecorded(string command, string expected)
    {
        (await _bot.SendAsync(command)).Should().BeTrue();

        _bot.Telegram.Calls.Should().ContainSingle();
        _bot.Telegram.LastText.Should().ContainEquivalentOf(expected);
    }

    [Theory]
    [InlineData("/unknown")]
    [InlineData("/stats")]
    [InlineData("спасибо")]
    public async Task WhatTheBotDoesntKnow_IsLeftAlone(string text)
    {
        (await _bot.SendAsync(text)).Should().BeFalse();

        _bot.Telegram.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ATextWithAnUnreadableAmount_ExplainsTheFormat()
    {
        await _bot.SendAsync("кофе 1.234.5 вчера");

        _bot.Telegram.LastText.Should().Be(BotText.Ru.AmountNotUnderstood);
    }

    [Fact]
    public async Task Stats_AreForTheDeveloperOnly()
    {
        (await _bot.SendAsync("/stats", from: BotHarness.AdminId)).Should().BeTrue();

        _bot.Telegram.LastText.Should().Contain("Статистика");
    }

    [Fact]
    public async Task AnEntry_IsTypedConfirmedAndUndone()
    {
        await _bot.SendAsync("1500 кофе");
        _bot.Telegram.LastText.Should().Contain("1500").And.Contain("кофе");

        await PressAsync("ty:e:", "1500 кофе");
        await PressAsync("tx:e:", "1500 кофе");
        await using var db = _bot.Db();
        var entry = await db.Transactions.AsNoTracking().SingleAsync();
        (entry.AmountMinor, entry.Type, entry.Note, entry.Source).Should().Be((150_000L, TransactionType.Expense, "кофе", TransactionSource.Bot));

        await PressAsync("undo:");
        (await db.Transactions.AnyAsync()).Should().BeFalse();
        _bot.Telegram.LastText.Should().Contain("кофе");

        await _bot.PressAsync($"undo:{entry.Id}");
        _bot.Telegram.LastText.Should().Be(BotText.Ru.AlreadyDeleted);
    }

    [Fact]
    public async Task ASign_SkipsTheQuestion_AndTheCategoryIsRemembered()
    {
        await _bot.SendAsync("-700 продукты");
        await PressAsync("tx:e:700", "-700 продукты");

        await using var db = _bot.Db();
        var category = await db.Transactions.Select(t => t.Category!.Name).SingleAsync();
        await _bot.SendAsync("-900 продукты");
        _bot.Telegram.LastText.Should().Contain(category);
    }

    [Fact]
    public async Task EveryButton_StopsSpinning_EvenWhenItMeansNothing()
    {
        foreach (var data in new[] { "cancel", "cancel_expense", "keep", "menu_stats", "menu_undo", "menu_income", "menu_goals", "nonsense", "tx:e:0" })
            await _bot.PressAsync(data, callbackId: "press " + data);

        _bot.Telegram.Calls.Where(c => c.Method == "answerCallbackQuery").Should().HaveCount(9);
    }

    [Fact]
    public async Task TheLanguage_SwitchesAndStays()
    {
        await _bot.SendAsync("/language");
        await _bot.SendAsync("/undo");
        _bot.Telegram.LastText.Should().Be(BotText.En.NothingToUndo);

        await _bot.SendAsync("/language ru");
        await _bot.SendAsync("/undo");
        _bot.Telegram.LastText.Should().Be(BotText.Ru.NothingToUndo);
    }

    [Fact]
    public async Task AnIdea_ReachesTheDeveloper_WhoseReplyReachesTheAuthor()
    {
        await _bot.SendAsync("/idea");
        await _bot.SendAsync("Хочу 3 темы", replyTo: _bot.Telegram.LastText);
        _bot.Telegram.LastText.Should().Be(BotText.Ru.FeedbackThanks);

        await using var db = _bot.Db();
        var feedback = await db.Feedback.SingleAsync();
        feedback.Text.Should().Be("Хочу 3 темы", "a reply to the prompt is the idea, not an entry of 3");

        await _bot.SendAsync("Сделаем", replyTo: $"💡 Idea #{feedback.Id} · bot", from: BotHarness.AdminId);
        (await db.OutboxMessages.SingleAsync(m => m.Kind == OutboxKind.FeedbackReply)).Text.Should().Contain("Сделаем");

        await _bot.SendAsync("Сделаем", replyTo: "💡 Idea #99 · bot", from: BotHarness.AdminId);
        _bot.Telegram.LastText.Should().Be(BotText.Ru.FeedbackAnswerNoAuthor(99));
    }

    [Fact]
    public async Task ASharedWallet_IsJoinedRecordedIntoAndSettled()
    {

        await using var db = _bot.Db();
        var owner = UserFactory.Create(777, "Анна", "ru");
        db.Users.Add(owner);
        await db.SaveChangesAsync();
        var wallet = new Wallet { Name = "Семья", InviteCode = "ABCD2345", SplitEnabled = true, CreatedAtUtc = DateTime.UtcNow };
        wallet.Members.Add(new WalletMember { UserId = owner.Id, Role = WalletRole.Owner, JoinedAtUtc = DateTime.UtcNow });
        db.Wallets.Add(wallet);
        await db.SaveChangesAsync();
        var walletId = wallet.Id;

        await _bot.SendAsync("/start join_XXXX2345");
        _bot.Telegram.LastText.Should().Be(BotText.Ru.InviteNotFound);
        await _bot.SendAsync("/start join_ABCD2345");
        _bot.Telegram.LastText.Should().Contain("Семья");

        // The owner paid for both, so half is owed; one press settles it however often it arrives.
        db.Transactions.Add(new Transaction { UserId = owner.Id, WalletId = walletId, AmountMinor = 1_000_000, Currency = "AMD", OccurredAtUtc = DateTime.UtcNow, CreatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        await _bot.SendAsync("/split");
        var settle = Button("st:");
        await _bot.PressAsync(settle, callbackId: "same");
        await _bot.PressAsync(settle, callbackId: "same");
        (await db.WalletSettlements.SingleAsync()).AmountMinor.Should().Be(500_000);
        _bot.Telegram.LastText.Should().Contain(BotText.Ru.SplitEven);

        // An entry can be moved out of the wallet and back.
        await _bot.PressAsync("tx:e:700:AMD", messageId: 50, question: "общее 700 хлеб");
        var entry = db.Transactions.AsNoTracking().Where(t => t.Note == "хлеб");
        (await entry.SingleAsync()).WalletId.Should().Be(walletId);
        await PressAsync("mv:");
        (await entry.SingleAsync()).WalletId.Should().BeNull();
        await PressAsync("mv:");
        (await entry.SingleAsync()).WalletId.Should().Be(walletId);
        await _bot.PressAsync($"mv:{(await entry.SingleAsync()).Id}:{walletId + 1}");
        _bot.Telegram.LastText.Should().Be(BotText.Ru.WalletUnavailable);

        await _bot.SendAsync("/wallet");
        await PressAsync("dw:0");
        await _bot.PressAsync($"wa:{(int)WalletAlertMode.Off}");
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.TelegramUserId == BotHarness.UserId);
        (user.DefaultWalletId, user.WalletAlerts).Should().Be(((long?)null, WalletAlertMode.Off));
    }

    [Fact]
    public async Task TheAccount_IsChosenForNewEntries_AndChangedOnARecordedOne()
    {
        await _bot.SendAsync("/language ru"); // creates the user
        await using var db = _bot.Db();
        var userId = await db.Users.Select(u => u.Id).SingleAsync();
        var card = new Account { UserId = userId, Name = "Ameria", Currency = "AMD", CreatedAtUtc = DateTime.UtcNow };
        var cash = new Account { UserId = userId, Name = "Cash", Kind = AccountKind.Cash, Currency = "AMD", CreatedAtUtc = DateTime.UtcNow };
        db.Accounts.AddRange(card, cash);
        await db.SaveChangesAsync();
        Task<long?> Account() => db.Transactions.AsNoTracking().Select(t => t.AccountId).SingleAsync();

        await _bot.SendAsync("/account");
        _bot.Telegram.LastButtons.Should().Equal($"da:{card.Id}", $"da:{cash.Id}", "da:0");
        await _bot.PressAsync("da:999");
        _bot.Telegram.LastText.Should().Be(BotText.Ru.AccountUnavailable);
        await _bot.PressAsync($"da:{card.Id}");

        await _bot.PressAsync("tx:e:700:AMD", messageId: 50, question: "700 хлеб");
        (await Account()).Should().Be(card.Id);

        await PressAsync("ap:");
        await PressAsync($"ac:1:{cash.Id}");
        (await Account()).Should().Be(cash.Id);
        _bot.Telegram.LastText.Should().Contain("💳 Cash");
        await _bot.PressAsync("ac:1:0");
        (await Account()).Should().BeNull();
    }

    [Fact]
    public async Task SomeoneElsesEntry_CantBeTouched()
    {
        await _bot.PressAsync("tx:e:700:AMD");

        foreach (var data in new[] { "undo:1", "mv:1:0", "ap:1", "ac:1:0", "rb:1:500" })
            await _bot.PressAsync(data, from: 666);

        await using var db = _bot.Db();
        (await db.Transactions.SingleAsync()).AmountMinor.Should().Be(70_000);
        _bot.Telegram.Calls.Where(c => c.Body["text"] is not null).Skip(1).Select(c => (string)c.Body["text"]!)
            .Should().OnlyContain(text => text == BotText.Ru.AlreadyDeleted || text == BotText.Ru.AccountUnavailable);
    }

    [Fact]
    public async Task AttachmentsThatCantBeRead_SaySo()
    {
        var chat = new { id = BotHarness.UserId };
        var from = new { id = BotHarness.UserId, first_name = "Vasya", language_code = "ru" };

        await _bot.ReceiveAsync(new { update_id = 1, message = new { message_id = 1, chat, from, voice = new { file_id = "v", duration = 3 } } });
        _bot.Telegram.LastText.Should().Be(BotText.Ru.VoiceOff);

        _bot.Telegram.File = [1, 2, 3];
        await _bot.ReceiveAsync(new { update_id = 2, message = new { message_id = 2, chat, from, document = new { file_id = "d", mime_type = "image/png" } } });
        _bot.Telegram.LastText.Should().Be(BotText.Ru.ReceiptNotRead(false));
    }

    [Fact]
    public async Task AVoiceMessage_IsShownAsText_AndGoesOnAsIfTyped()
    {
        using var bot = new BotHarness(speech: true);
        bot.Telegram.File = [1, 2, 3];
        bot.Telegram.Speech = " 1500 кофе. ";

        await bot.ReceiveAsync(new
        {
            update_id = 1,
            message = new { message_id = 1, chat = new { id = BotHarness.UserId }, from = new { id = BotHarness.UserId, language_code = "ru" }, voice = new { file_id = "v", duration = 3 } }
        });
        var transcript = (string)bot.Telegram.Calls[0].Body["text"]!;
        transcript.Should().Be("🎙 1500 кофе");
        ((long)bot.Telegram.Calls[1].Body["reply_parameters"]!["message_id"]!).Should().Be(10, "the question replies to the transcript");

        await bot.PressAsync("tx:e:1500:AMD", question: transcript);
        await using var db = bot.Db();
        var entry = await db.Transactions.SingleAsync();
        (entry.Note, entry.Source).Should().Be(("кофе", TransactionSource.Voice));
    }

    [Fact]
    public async Task AnUpdateOfAnUnknownShape_DoesntBlockTheOthers()
    {
        var http = new AnsweringHandler("""
            {"ok":true,"result":[
              {"update_id":7,"message":{"message_id":"not a number"}},
              {"update_id":8,"message":{"message_id":1,"text":"hi","chat":{"id":5,"type":"private"},"from":{"id":5,"is_bot":false,"first_name":"V"}}}]}
            """);
        var telegram = new TelegramApi(http, new ConfigurationBuilder().Build(), NullLogger<TelegramApi>.Instance);

        var updates = await telegram.GetUpdatesAsync(7, 0, default);

        updates!.Select(u => (u.UpdateId, u.Message?.Text)).Should().Equal((7, null), (8, "hi"));
    }

    [Fact]
    public async Task AnErrorFromTelegram_IsNotAnEmptyAnswer()
    {
        var http = new AnsweringHandler("""{"ok":false,"error_code":409,"description":"Conflict"}""");
        var telegram = new TelegramApi(http, new ConfigurationBuilder().Build(), NullLogger<TelegramApi>.Instance);

        (await telegram.GetUpdatesAsync(1, 0, default)).Should().BeNull();
    }

    /// <summary>Presses the button of the last keyboard whose data starts with <paramref name="prefix"/>.</summary>
    private Task<bool> PressAsync(string prefix, string? question = null) => _bot.PressAsync(Button(prefix), question: question);

    private string Button(string prefix) => _bot.Telegram.LastButtons.First(b => b.StartsWith(prefix, StringComparison.Ordinal));

    public void Dispose() => _bot.Dispose();

    private sealed class AnsweringHandler(string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
