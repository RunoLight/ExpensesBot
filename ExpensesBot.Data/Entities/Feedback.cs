namespace ExpensesBot.Data.Entities;

/// <summary>What a piece of feedback is about.</summary>
public static class FeedbackKind
{
    public const string Idea = "idea";
    public const string Problem = "problem";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [Idea, Problem, Other];
}

/// <summary>
/// An idea or a problem a user sent from the Mini App or the bot. The Worker
/// forwards new ones to the developer's Telegram chat and marks them forwarded,
/// so the table is both the inbox and its own outbox.
/// </summary>
public sealed class Feedback
{
    public const int MaxTextLength = 2000;

    public long Id { get; set; }

    /// <summary>The author; kept as null if they delete their account.</summary>
    public long? UserId { get; set; }

    public User? User { get; set; }

    /// <summary>One of <see cref="FeedbackKind"/>.</summary>
    public string Kind { get; set; } = FeedbackKind.Idea;

    public string Text { get; set; } = string.Empty;

    /// <summary>"app" or "bot".</summary>
    public string Source { get; set; } = "app";

    /// <summary>Mini App build, when sent from it.</summary>
    public string? AppVersion { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? ForwardedAtUtc { get; set; }
}
