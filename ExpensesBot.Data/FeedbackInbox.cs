using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

public enum FeedbackStatus
{
    Saved,
    Empty,
    TooLong,
    TooMany
}

/// <summary>Accepts ideas and problem reports; shared by the API (Mini App) and the bot.</summary>
public static class FeedbackInbox
{
    /// <summary>Enough for a burst of ideas, too few to flood the developer's chat.</summary>
    public const int MaxPerDay = 10;

    public static async Task<FeedbackStatus> SubmitAsync(
        ExpensesDbContext db,
        long userId,
        string? kind,
        string? text,
        string source,
        string? appVersion,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return FeedbackStatus.Empty;

        if (trimmed.Length > Feedback.MaxTextLength)
            return FeedbackStatus.TooLong;

        var dayAgo = nowUtc.AddDays(-1);
        if (await db.Feedback.CountAsync(f => f.UserId == userId && f.CreatedAtUtc >= dayAgo, ct) >= MaxPerDay)
            return FeedbackStatus.TooMany;

        db.Feedback.Add(new Feedback
        {
            UserId = userId,
            Kind = kind is not null && FeedbackKind.All.Contains(kind) ? kind : FeedbackKind.Idea,
            Text = trimmed,
            Source = source,
            AppVersion = appVersion is { Length: > 0 and <= 64 } ? appVersion : null,
            CreatedAtUtc = nowUtc
        });

        await db.SaveChangesAsync(ct);
        return FeedbackStatus.Saved;
    }
}
