using System.Net;
using System.Text.Json;
using ExpensesBot.Data;
using ExpensesBot.Worker.Bot;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker.Tests;

/// <summary>The whole bot over a fake Telegram: updates go in as Telegram's JSON, the calls it makes come out.</summary>
public sealed class BotHarness : IDisposable
{
    public const string Token = "TEST:TOKEN";
    public const long UserId = 555001;
    public const long AdminId = 900;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly ServiceProvider _services;
    private readonly TelegramBotHandler _bot;
    private int _updateId;

    public BotHarness(TimeProvider? clock = null, bool speech = false)
    {
        clock ??= TimeProvider.System;
        _connection.Open();

        var http = new FakeHttpClientFactory(Telegram);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Telegram:BotToken"] = Token,
            ["Telegram:AdminChatId"] = AdminId.ToString(),
            ["Speech:ApiKey"] = speech ? "key" : null
        }).Build();

        var services = new ServiceCollection();
        services.AddDbContext<ExpensesDbContext>(o => o.UseSqlite(_connection));
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHttpClientFactory>(http);
        services.AddSingleton(clock);
        services.AddSingleton<ActivityTracker>();
        services.AddSingleton<ReceiptImageReader>();
        services.AddTelegramBot();
        services.AddSingleton(new BotRateLimiter(clock, burst: 1000));
        _services = services.BuildServiceProvider();
        using (var scope = _services.CreateScope())
            scope.ServiceProvider.GetRequiredService<ExpensesDbContext>().Database.Migrate();

        _bot = _services.GetRequiredService<TelegramBotHandler>();
    }

    public FakeTelegram Telegram { get; } = new();

    public ExpensesDbContext Db() => _services.CreateScope().ServiceProvider.GetRequiredService<ExpensesDbContext>();

    public Task<bool> ReceiveAsync(object update) => _bot.ProcessUpdateAsync(
        JsonSerializer.Deserialize<Update>(JsonSerializer.Serialize(update, TelegramJson.Options), TelegramJson.Options)!, default);

    /// <summary>A message typed in the chat.</summary>
    public Task<bool> SendAsync(string text, string? replyTo = null, long from = UserId) => ReceiveAsync(new
    {
        update_id = ++_updateId,
        message = new
        {
            message_id = 1000 + _updateId,
            text,
            chat = new { id = from },
            from = Person(from),
            reply_to_message = replyTo is null ? null : new { message_id = 1, text = replyTo }
        }
    });

    /// <summary>A pressed button under the bot's message, which may itself reply to the user's.</summary>
    public Task<bool> PressAsync(string data, int messageId = 11, string? question = null, string? callbackId = null, long from = UserId) => ReceiveAsync(new
    {
        update_id = ++_updateId,
        callback_query = new
        {
            id = callbackId ?? $"cb-{_updateId}",
            data,
            from = Person(from),
            message = new
            {
                message_id = messageId,
                chat = new { id = from },
                reply_to_message = question is null ? null : new { message_id = 1, text = question }
            }
        }
    });

    private static object Person(long id) => new { id, first_name = id == UserId ? "Vasya" : $"User {id}", language_code = "ru" };

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    public sealed class FakeTelegram : HttpMessageHandler
    {
        public List<(string Method, JObject Body)> Calls { get; } = [];

        /// <summary>The bytes a getFile download returns (a receipt photo).</summary>
        public byte[]? File { get; set; }

        /// <summary>What the speech service hears.</summary>
        public string? Speech { get; set; }

        /// <summary>The text of the last message sent or edited.</summary>
        public string LastText => Calls.Last(c => c.Body["text"] is not null).Body["text"]!.Value<string>()!;

        /// <summary>The callback data of every button under the last message that had any.</summary>
        public List<string> LastButtons => Calls.Last(c => c.Body.SelectToken("reply_markup.inline_keyboard") is not null)
            .Body["reply_markup"]!["inline_keyboard"]!.SelectMany(row => row)
            .Select(b => b["callback_data"]?.Value<string>()).OfType<string>().ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.Contains("/file/bot", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(File ?? []) };
            if (request.RequestUri.Segments[^1] == "getFile")
                return Json($"{{\"ok\":true,\"result\":{{\"file_path\":\"photos/receipt.png\",\"file_size\":{File?.Length ?? 0}}}}}");

            if (request.RequestUri.Segments[^1] == "transcriptions")
                return Json(new JObject { ["text"] = Speech }.ToString());

            var method = request.RequestUri!.Segments[^1];
            var body = request.Content is null ? new JObject() : JObject.Parse(await request.Content.ReadAsStringAsync(ct));
            lock (Calls)
                Calls.Add((method, body));

            return Json("{\"ok\":true,\"result\":{\"message_id\":10}}");
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
