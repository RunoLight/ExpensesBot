using System.Text;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker;

/// <summary>
/// Sends new ideas and problem reports to the developer's Telegram chat
/// (<c>Telegram:AdminChatId</c>, usually the developer's own Telegram user id)
/// and marks them forwarded. Without the setting feedback just stays in the
/// database.
/// </summary>
public sealed class FeedbackForwarder(
    ILogger<FeedbackForwarder> logger,
    IServiceProvider serviceProvider,
    TelegramSender sender,
    IConfiguration configuration,
    TimeProvider clock)
{
    private const int BatchSize = 20;

    private long? AdminChatId => ReadAdminChatId(configuration);

    /// <summary>Read as text: docker-compose passes an empty string when the variable isn't set.</summary>
    public static long? ReadAdminChatId(IConfiguration configuration) =>
        long.TryParse(configuration["Telegram:AdminChatId"], System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>
    /// The feedback a forwarded message is about: its first line carries "#42".
    /// Replying to that message in the admin chat answers the author.
    /// </summary>
    public static long? ReadFeedbackId(string? forwardedText)
    {
        var firstLine = forwardedText?.Split('\n', 2)[0];
        var match = firstLine is null ? null : System.Text.RegularExpressions.Regex.Match(firstLine, @"#(\d+)");
        return match is { Success: true } && long.TryParse(match.Groups[1].Value, out var id) ? id : null;
    }

    public async Task ForwardAsync(string botToken, CancellationToken ct)
    {
        if (AdminChatId is not { } chatId)
            return;

        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();

        var pending = await db.Feedback
            .Include(f => f.User)
            .Where(f => f.ForwardedAtUtc == null)
            .OrderBy(f => f.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var feedback in pending)
        {
            var result = await sender.SendTextAsync(botToken, chatId, Format(feedback), ct);

            if (result.Status == DeliveryStatus.RetryLater)
            {
                logger.LogWarning("Forwarding feedback #{FeedbackId} failed, will retry: {Error}", feedback.Id, result.Error);
                break;
            }

            if (result.Status == DeliveryStatus.Rejected)
                logger.LogError("Telegram rejected feedback #{FeedbackId} for the admin chat: {Error}", feedback.Id, result.Error);

            feedback.ForwardedAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>"💡 Idea #42 · app 1.0.0\nFrom: Анна (Telegram 123, ru)\n\ntext". Reply to it to answer.</summary>
    public static string Format(Feedback feedback)
    {
        var title = feedback.Kind switch
        {
            FeedbackKind.Problem => "🐞 Problem",
            FeedbackKind.Other => "💬 Message",
            _ => "💡 Idea"
        };

        var text = new StringBuilder(title).Append(" #").Append(feedback.Id).Append(" · ").Append(feedback.Source);
        if (feedback.AppVersion is { } version)
            text.Append(' ').Append(version);

        text.Append('\n').Append("From: ");
        text.Append(feedback.User is { } user
            ? $"{user.DisplayName ?? "—"} (Telegram {user.TelegramUserId}, {user.Language})"
            : "deleted account");

        return text.Append("\n\n").Append(feedback.Text)
            .Append(feedback.UserId is null ? "" : "\n\n↩️ Reply to this message to answer.").ToString();
    }
}
