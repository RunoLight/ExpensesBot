using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExpensesBot.Worker.Bot;

// The part of the Bot API the bot reads and writes: https://core.telegram.org/bots/api

public sealed record Update(long UpdateId, Message? Message = null, CallbackQuery? CallbackQuery = null);

public sealed record Message(
    long MessageId,
    Chat Chat,
    Sender? From = null,
    string? Text = null,
    Message? ReplyToMessage = null,
    Voice? Voice = null,
    IReadOnlyList<PhotoSize>? Photo = null,
    Document? Document = null);

/// <summary>A pressed button. <see cref="Message"/> is the bot's message it was under.</summary>
public sealed record CallbackQuery(string Id, Sender From, string? Data = null, Message? Message = null);

/// <summary>Telegram's "User"; named so it isn't mistaken for the app's.</summary>
public sealed record Sender(long Id, string? FirstName = null, string? LanguageCode = null);

public sealed record Chat(long Id);

public sealed record Voice(string FileId, int Duration = 0);

public sealed record PhotoSize(string FileId);

public sealed record Document(string FileId, string? MimeType = null);

/// <summary>Every answer of the Bot API: the result, or why there is none.</summary>
public sealed record TelegramResponse<T>(bool Ok, T? Result = default, string? Description = null, ResponseParameters? Parameters = null);

public sealed record ResponseParameters(int? RetryAfter = null);

public sealed record TelegramFile(string? FilePath = null, long? FileSize = null);

/// <summary>What goes under a message: buttons, or the box for a reply.</summary>
public abstract record ReplyMarkup;

public sealed record Keyboard(IReadOnlyList<IReadOnlyList<Button>> InlineKeyboard) : ReplyMarkup
{
    /// <summary>Takes the buttons away from a message.</summary>
    public static readonly Keyboard Empty = new([]);

    public static Keyboard Row(params Button[] buttons) => new([buttons]);
}

public sealed record Button(string Text, string? CallbackData = null, WebApp? WebApp = null)
{
    /// <summary>Sends <paramref name="data"/> back to the bot (64 bytes at most).</summary>
    public static Button Press(string text, string data) => new(text, data);

    /// <summary>Opens the Mini App.</summary>
    public static Button Open(string text, string url) => new(text, WebApp: new WebApp(url));
}

public sealed record WebApp(string Url);

/// <summary>Telegram opens a reply to the message by itself.</summary>
public sealed record ReplyPrompt(string InputFieldPlaceholder) : ReplyMarkup
{
    public bool ForceReply => true;
}

public sealed record ReplyParameters(long MessageId, bool AllowSendingWithoutReply = true);

public static class TelegramJson
{
    /// <summary>snake_case names, nulls left out, texts readable rather than \u-escaped.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Null when the text isn't the expected JSON.</summary>
    public static T? TryRead<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
