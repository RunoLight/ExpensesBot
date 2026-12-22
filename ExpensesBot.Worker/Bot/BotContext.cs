using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// One update being handled: who wrote, where to answer, their language and the database. The handlers
/// are shared by all chats and keep nothing between updates; whatever belongs to one update is here.
/// </summary>
public sealed class BotContext(
    ExpensesDbContext db, TelegramApi telegram, TimeProvider clock, string webAppUrl, Sender sender, Message message, CallbackQuery? button)
{
    private User? _user;

    public ExpensesDbContext Db => db;
    public DateTime Now => clock.GetUtcNow().UtcDateTime;
    public string WebAppUrl => webAppUrl;

    public Sender Sender => sender;
    public long ChatId => message.Chat.Id;

    /// <summary>The user's message, or the bot's one whose button was pressed.</summary>
    public Message Message => message;

    /// <summary>The id of this very press; empty for a typed message.</summary>
    public string CallbackId => button?.Id ?? "";

    /// <summary>Texts in the user's saved language, or in their Telegram app's language before the first entry.</summary>
    public BotText Text { get; private set; } = BotText.For(Languages.FromTelegram(sender.LanguageCode));

    /// <summary>Looks the user up; someone new is only saved once something needs them to exist.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        _user = await FindUserAsync(ct);
        if (_user is not null)
            Text = BotText.For(_user.Language);
    }

    /// <summary>False for someone who has only read the bot's messages so far.</summary>
    public bool IsKnownUser => _user is not null;

    public async Task<User> GetUserAsync(CancellationToken ct)
    {
        if (_user is not null)
            return _user;

        db.Users.Add(UserFactory.Create(sender.Id, sender.FirstName, Languages.FromTelegram(sender.LanguageCode), Now));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Created concurrently by the API (first Mini App launch).
        }

        db.ChangeTracker.Clear();
        return _user = await FindUserAsync(ct) ?? throw new InvalidOperationException($"Telegram user {sender.Id} couldn't be saved.");
    }

    public Task<long?> SendAsync(string text, CancellationToken ct, ReplyMarkup? markup = null, long? replyTo = null) =>
        telegram.SendAsync(ChatId, text, markup, replyTo, ct);

    /// <summary>A message with a button that opens the Mini App, on a given screen if there is one.</summary>
    public Task SendAppLinkAsync(string text, string buttonText, CancellationToken ct, string? screen = null) =>
        SendAsync(text, ct, Keyboard.Row(Button.Open(buttonText, screen is null ? webAppUrl : MiniAppLinks.Open(webAppUrl, screen))));

    /// <summary>
    /// Shows the next step: in place of the message whose button was pressed, so the chat keeps one
    /// message per question, or as a new message after a typed command.
    /// </summary>
    public Task ShowAsync(string text, CancellationToken ct, Keyboard? keyboard = null, long? replyTo = null) =>
        button is not null
            ? telegram.EditAsync(ChatId, message.MessageId, text, keyboard, ct)
            : SendAsync(text, ct, keyboard is { InlineKeyboard.Count: 0 } ? null : keyboard, replyTo);

    /// <summary>Replaces the buttons under the message whose button was pressed.</summary>
    public Task ShowKeyboardAsync(Keyboard keyboard, CancellationToken ct) =>
        telegram.EditKeyboardAsync(ChatId, message.MessageId, keyboard, ct);

    /// <summary>
    /// For buttons that move money and stay on screen: false when this very press was handled before.
    /// The mark is saved by the caller together with the change.
    /// </summary>
    public async Task<bool> TryMarkPressAsync(CancellationToken ct)
    {
        if (await db.ProcessedCallbacks.AnyAsync(x => x.Id == CallbackId, ct))
            return false;

        db.ProcessedCallbacks.Add(new ProcessedCallback { Id = CallbackId, CreatedAtUtc = Now });
        return true;
    }

    private Task<User?> FindUserAsync(CancellationToken ct) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.TelegramUserId == sender.Id, ct);
}
