using System.Net;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker.Tests;

/// <summary>The bot end to end with a fake Telegram: a forwarded bank SMS becomes an entry on the card's account.</summary>
public sealed class BankMessageBotTests : IDisposable
{
    private const long TelegramUserId = 555001;
    private const string Token = "TEST:TOKEN";
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FakeTelegram _telegram = new();
    private readonly ServiceProvider _services;
    private readonly TelegramBotHandler _bot;

    public BankMessageBotTests()
    {
        _connection.Open();
        var services = new ServiceCollection();
        services.AddDbContext<ExpensesDbContext>(o => o.UseSqlite(_connection));
        _services = services.BuildServiceProvider();
        using (var scope = _services.CreateScope())
            scope.ServiceProvider.GetRequiredService<ExpensesDbContext>().Database.Migrate();

        var clock = TimeProvider.System;
        _bot = new TelegramBotHandler(NullLogger<TelegramBotHandler>.Instance, new FakeHttpClientFactory(_telegram), _services,
            new ConfigurationBuilder().Build(), new BotRateLimiter(clock), clock);
    }

    private ExpensesDbContext Db() => _services.CreateScope().ServiceProvider.GetRequiredService<ExpensesDbContext>();

    private static JObject Message(int id, string text) => JObject.FromObject(new
    {
        update_id = id,
        message = new { message_id = id, text, chat = new { id = TelegramUserId }, from = new { id = TelegramUserId, first_name = "Vasya", language_code = "ru" } }
    });

    [Fact]
    public async Task ANewcomer_GetsFirstSteps_AndATipAfterTheFirstEntryOnly()
    {
        await _bot.ProcessUpdateAsync(Token, Message(1, "/start"), default);
        var welcome = _telegram.Calls.Single(c => c.Method == "sendMessage");
        welcome.Body["text"]!.Value<string>().Should().Contain("1500 кофе").And.Contain("/help");
        welcome.Body["reply_markup"]!.ToString().Should().Contain("web_app");

        for (var i = 0; i < 2; i++)
        {
            await _bot.ProcessUpdateAsync(Token, Message(2 + i, "1500 кофе"), default);
            for (var tap = 0; tap < 3; tap++)
            {
                await using var check = Db();
                if (await check.Transactions.CountAsync() > i)
                    break;

                // The bot asks (the type, then the category): answer with the first choice.
                var asked = _telegram.Calls.Where(c => c.Body.SelectToken("reply_markup.inline_keyboard") != null).ToList();
                var record = asked[^1].Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r)
                    .First(b => b["callback_data"]?.Value<string>() is { } data && (data.StartsWith("tx:") || data.StartsWith("ty:")));
                await _bot.ProcessUpdateAsync(Token, JObject.FromObject(new
                {
                    update_id = 10 + i * 3 + tap,
                    callback_query = new
                    {
                        id = $"cb{i}{tap}",
                        data = record["callback_data"]!.Value<string>(),
                        from = new { id = TelegramUserId, first_name = "Vasya", language_code = "ru" },
                        message = new { message_id = 20 + i, chat = new { id = TelegramUserId }, reply_to_message = new { message_id = 2 + i, text = "1500 кофе" } }
                    }
                }), default);
            }
        }

        await using var db = Db();
        (await db.Transactions.CountAsync()).Should().Be(2);
        var tip = await db.OutboxMessages.SingleAsync(m => m.Kind == OutboxKind.Onboarding);
        tip.Text.Should().Contain("Первая запись");
        tip.ButtonScreen.Should().Be("accounts");

        _telegram.Calls.Clear();
        await _bot.ProcessUpdateAsync(Token, Message(30, "/start"), default);
        _telegram.Calls.Single(c => c.Method == "sendMessage").Body["text"]!.Value<string>().Should().Contain("/undo", "an old hand gets every command");
    }

    [Fact]
    public async Task AForwardedSms_GoesToTheCardsAccount_InOneTap_AndOffersTheBankBalance()
    {
        await _bot.ProcessUpdateAsync(Token, Message(1, "1 кофе"), default); // creates the user
        await using (var db = Db())
        {
            var user = await db.Users.SingleAsync();
            db.Accounts.Add(new Account { UserId = user.Id, Name = "Ameria", Currency = "AMD", CardSuffix = "1234", OpeningBalanceMinor = 50_000_00, CreatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        const string sms = "PURCHASE 5,000.00 AMD, CARD ****1234, SAS SUPERMARKET, BALANCE 40,000.00 AMD";
        _telegram.Calls.Clear();
        await _bot.ProcessUpdateAsync(Token, Message(2, sms), default);

        var question = _telegram.Calls.Single(c => c.Method == "sendMessage");
        question.Body["text"]!.Value<string>().Should().Contain("Из банка").And.Contain("💳 Ameria").And.Contain("5000 AMD").And.Contain("SAS SUPERMARKET");
        var noCategory = question.Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r).Last(b => b["callback_data"]!.Value<string>()!.StartsWith("tx:"));

        // The tap: the bot's question replies to the SMS, so the note and the card are read back from it.
        _telegram.Calls.Clear();
        await _bot.ProcessUpdateAsync(Token, JObject.FromObject(new
        {
            update_id = 3,
            callback_query = new
            {
                id = "cb",
                data = noCategory["callback_data"]!.Value<string>(),
                from = new { id = TelegramUserId, first_name = "Vasya", language_code = "ru" },
                message = new { message_id = 10, chat = new { id = TelegramUserId }, reply_to_message = new { message_id = 2, text = sms } }
            }
        }), default);

        await using (var db = Db())
        {
            var entry = await db.Transactions.SingleAsync(t => t.AmountMinor == 5_000_00);
            entry.Note.Should().Be("SAS SUPERMARKET");
            entry.Source.Should().Be(TransactionSource.BankMessage);
            (await db.Accounts.SingleAsync()).Id.Should().Be(entry.AccountId!.Value);
        }

        var recorded = _telegram.Calls.Single(c => c.Method == "editMessageText");
        var reconcile = recorded.Body["reply_markup"]!["inline_keyboard"]!.SelectMany(r => r)
            .Single(b => b["callback_data"]!.Value<string>()!.StartsWith(BotAccounts.BalancePrefix));
        reconcile["text"]!.Value<string>().Should().Contain("40000");

        // The same SMS again is pointed out as already recorded.
        _telegram.Calls.Clear();
        await _bot.ProcessUpdateAsync(Token, Message(4, sms), default);
        _telegram.Calls.Single(c => c.Method == "sendMessage").Body["text"]!.Value<string>().Should().Contain("уже записано");
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private sealed class FakeTelegram : HttpMessageHandler
    {
        public List<(string Method, JObject Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var method = request.RequestUri!.Segments[^1];
            var body = request.Content is null ? new JObject() : JObject.Parse(await request.Content.ReadAsStringAsync(ct));
            lock (Calls)
                Calls.Add((method, body));

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"result\":{\"message_id\":10}}") };
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
