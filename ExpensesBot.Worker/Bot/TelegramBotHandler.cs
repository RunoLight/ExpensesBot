using System.Diagnostics;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.ServiceDefaults;

namespace ExpensesBot.Worker.Bot;

/// <summary>
/// Takes Telegram's updates in: limits their rate, marks the user active and passes each one
/// to the handler it belongs to.
/// </summary>
public sealed class TelegramBotHandler(
    ILogger<TelegramBotHandler> logger,
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    TelegramApi telegram,
    BotRateLimiter rateLimiter,
    ActivityTracker activityTracker,
    TimeProvider clock,
    IEnumerable<IBotCommands> commandHandlers,
    IEnumerable<IBotButtons> buttonHandlers,
    EntryHandler entries,
    FeedbackHandler feedback)
{
    private readonly Dictionary<string, IBotCommands> _commands =
        commandHandlers.SelectMany(h => h.Commands.Select(name => (name, h))).ToDictionary(x => x.name, x => x.h);

    private readonly IBotButtons[] _buttons = buttonHandlers.ToArray();

    private string WebAppUrl =>
        configuration["Telegram:WebAppUrl"] ?? "https://runolight.github.io/ExpensesBot/";

    /// <summary>False when there was nothing to do, or it failed (which is logged).</summary>
    public async Task<bool> ProcessUpdateAsync(Update update, CancellationToken ct)
    {
        var type = update.CallbackQuery is not null ? "callback" : update.Message is not null ? "message" : "other";

        // The Worker has no incoming HTTP requests, so each update is a trace root.
        using var activity = Telemetry.ActivitySource.StartActivity("bot.update");
        activity?.SetTag("telegram.update.type", type);
        Telemetry.BotUpdates.Add(1, new KeyValuePair<string, object?>("type", type));

        try
        {
            return await RouteAsync(update.CallbackQuery, update.CallbackQuery?.Message ?? update.Message,
                update.CallbackQuery?.From ?? update.Message?.From, activity, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogError(ex, "Error processing update {UpdateId}", update.UpdateId);
            return false;
        }
    }

    private async Task<bool> RouteAsync(CallbackQuery? button, Message? message, Sender? sender, Activity? activity, CancellationToken ct)
    {
        try
        {
            if (sender is null)
                return false;

            if (!rateLimiter.TryAcquire(sender.Id, out var shouldWarn))
            {
                activity?.SetTag("bot.rate_limited", true);
                logger.LogWarning("Rate limit exceeded by Telegram user {TelegramUserId}", sender.Id);

                // No database round trip on this path: answer in the language of the user's Telegram app.
                if (shouldWarn && message is not null)
                    await telegram.SendAsync(message.Chat.Id, BotText.For(Languages.FromTelegram(sender.LanguageCode)).TooManyMessages, null, null, ct);
                return false;
            }

            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            await MarkActiveAsync(db, sender, ct);

            // A button of a message sent through an inline query comes without the message.
            if (message is null)
                return false;

            var context = new BotContext(db, telegram, clock, WebAppUrl, sender, message, button);
            await context.LoadAsync(ct);
            return button is null ? await ReadMessageAsync(context, ct) : await PressAsync(context, button.Data ?? "", ct);
        }
        finally
        {
            // Whatever happened, the button must stop spinning.
            if (button is not null)
                await telegram.AnswerCallbackAsync(button.Id, ct);
        }
    }

    private async Task<bool> ReadMessageAsync(BotContext context, CancellationToken ct)
    {
        if (await entries.TryReadAttachmentAsync(context, ct))
            return true;

        if (string.IsNullOrWhiteSpace(context.Message.Text))
            return false;

        if (await feedback.TryReadReplyAsync(context, ct))
            return true;

        var command = BotCommand.Read(context.Message.Text);
        if (_commands.TryGetValue(command.Name, out var handler) && await handler.HandleAsync(context, command, ct))
            return true;

        return await entries.TryReadTextAsync(context, ct);
    }

    private async Task<bool> PressAsync(BotContext context, string data, CancellationToken ct)
    {
        foreach (var handler in _buttons)
        {
            if (await handler.TryPressAsync(context, data, ct))
                return true;
        }

        return false;
    }

    /// <summary>Usage statistics: the first message or button of a day marks the user active in the bot.</summary>
    private async Task MarkActiveAsync(ExpensesDbContext db, Sender sender, CancellationToken ct)
    {
        try
        {
            await activityTracker.MarkTelegramUserAsync(db, sender.Id, ActivityChannel.Bot, clock.GetUtcNow().UtcDateTime, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Couldn't record bot activity");
            db.ChangeTracker.Clear();
        }
    }
}
