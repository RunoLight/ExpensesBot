using System.Net.Http.Json;
using System.Text.Json;
using ExpensesBot.ServiceDefaults;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// The Bot API calls a conversation needs. A refused or failed call is logged, not thrown: the user
/// has moved on, and the entry is saved either way. (Notifications, which must arrive, go through
/// the outbox and <see cref="TelegramSender"/>.)
/// </summary>
public sealed class TelegramApi(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger<TelegramApi> logger)
{
    /// <returns>The new message's id, or null when Telegram refused it.</returns>
    public async Task<long?> SendAsync(long chatId, string text, ReplyMarkup? markup, long? replyTo, CancellationToken ct)
    {
        var answer = await CallAsync("sendMessage", new
        {
            ChatId = chatId,
            Text = text,
            ReplyMarkup = (object?)markup,
            ReplyParameters = replyTo is { } id ? new ReplyParameters(id) : null
        }, ct);

        return answer is null ? null : TelegramJson.TryRead<TelegramResponse<Message>>(answer)?.Result?.MessageId;
    }

    /// <summary>Without <paramref name="keyboard"/> the message loses its buttons.</summary>
    public Task EditAsync(long chatId, long messageId, string text, Keyboard? keyboard, CancellationToken ct) =>
        CallAsync("editMessageText", new { ChatId = chatId, MessageId = messageId, Text = text, ReplyMarkup = keyboard }, ct);

    /// <summary>Changes only the buttons under a message.</summary>
    public Task EditKeyboardAsync(long chatId, long messageId, Keyboard keyboard, CancellationToken ct) =>
        CallAsync("editMessageReplyMarkup", new { ChatId = chatId, MessageId = messageId, ReplyMarkup = keyboard }, ct);

    /// <summary>Stops the pressed button's spinner.</summary>
    public Task AnswerCallbackAsync(string callbackId, CancellationToken ct) =>
        CallAsync("answerCallbackQuery", new { CallbackQueryId = callbackId }, ct);

    /// <summary>
    /// Long polling: Telegram holds the request until an update arrives or <paramref name="timeoutSeconds"/> pass.
    /// Null when it answered with an error.
    /// </summary>
    public async Task<IReadOnlyList<Update>?> GetUpdatesAsync(long offset, int timeoutSeconds, CancellationToken ct)
    {
        using var http = httpClientFactory.CreateClient();
        var answer = await http.GetFromJsonAsync<TelegramResponse<List<JsonElement>>>(
            Address($"getUpdates?offset={offset}&timeout={timeoutSeconds}"), TelegramJson.Options, ct);

        if (answer is not { Ok: true, Result: { } results })
        {
            logger.LogWarning("Telegram getUpdates returned an error: {Description}", answer?.Description);
            return null;
        }

        return results.Select(ReadUpdate).ToList();
    }

    /// <summary>A file sent to the bot, or null when it's gone or larger than <paramref name="maxBytes"/>.</summary>
    public async Task<byte[]?> DownloadAsync(string fileId, long maxBytes, CancellationToken ct)
    {
        using var http = httpClientFactory.CreateClient();
        var answer = await http.GetFromJsonAsync<TelegramResponse<TelegramFile>>(
            Address($"getFile?file_id={Uri.EscapeDataString(fileId)}"), TelegramJson.Options, ct);

        return answer?.Result is { FilePath: { } path } file && !(file.FileSize > maxBytes)
            ? await http.GetByteArrayAsync($"https://api.telegram.org/file/bot{Token}/{path}", ct)
            : null;
    }

    /// <summary>
    /// Updates are read one by one: one of an unexpected shape becomes an empty update that is
    /// skipped and confirmed, instead of failing the whole batch on every poll.
    /// </summary>
    private Update ReadUpdate(JsonElement json)
    {
        try
        {
            return json.Deserialize<Update>(TelegramJson.Options)!;
        }
        catch (JsonException ex)
        {
            var id = json.GetProperty("update_id").GetInt64();
            logger.LogError(ex, "Couldn't read update {UpdateId}", id);
            return new Update(id);
        }
    }

    /// <summary>The body of a successful answer, or null.</summary>
    private async Task<string?> CallAsync(string method, object payload, CancellationToken ct)
    {
        try
        {
            using var http = httpClientFactory.CreateClient();
            using var response = await http.PostAsJsonAsync(Address(method), payload, TelegramJson.Options, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.IsSuccessStatusCode)
                return body;

            logger.LogWarning("Telegram {Method} failed: {Status} {Body}", method, (int)response.StatusCode, body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Telegram {Method} call failed", method);
        }

        return null;
    }

    private string? Token => TelegramBotToken.Get(configuration);

    private string Address(string method) => $"https://api.telegram.org/bot{Token}/{method}";
}
