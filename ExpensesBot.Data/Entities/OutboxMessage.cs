namespace ExpensesBot.Data.Entities;

public enum OutboxStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

/// <summary>
/// A Telegram message waiting to be delivered (transactional outbox). The API and the
/// Worker add it in the same SaveChanges as the change it is about, so the message
/// exists if and only if that change was committed; the Worker's
/// <c>OutboxDispatcher</c> delivers it and retries transient failures.
/// </summary>
/// <summary>Values of <see cref="OutboxMessage.Kind"/>.</summary>
public static class OutboxKind
{
    public const string DailyReminder = "daily-reminder";
    public const string WeeklyReport = "weekly-report";
    public const string BudgetAlert = "budget-alert";
    public const string WalletTransaction = "wallet-transaction";
    public const string WalletDigest = "wallet-digest";
    public const string FeedbackReply = "feedback-reply";
    public const string ReserveReminder = "reserve-reminder";
    public const string MonthlyReport = "monthly-report";
    public const string BankMessage = "bank-message";
    public const string PayoutReminder = "payout-reminder";
    public const string Onboarding = "onboarding";
}

public sealed class OutboxMessage
{
    public const int MaxTextLength = 4096;
    public const int MaxKindLength = 32;
    public const int MaxErrorLength = 500;

    public long Id { get; set; }

    /// <summary>Recipient; the chat id is the user's Telegram id.</summary>
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>What the message is, for logs and metrics ("daily-reminder", "wallet-transaction", …).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Plain text, sent without parse_mode so user-entered names can't break it.</summary>
    public string Text { get; set; } = string.Empty;

    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;

    public int Attempts { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Not delivered before this moment; moved forward after a transient failure.</summary>
    public DateTime NextAttemptAtUtc { get; set; }

    public DateTime? SentAtUtc { get; set; }

    public string? LastError { get; set; }

    public const int MaxButtonTextLength = 64;

    /// <summary>A button under the message that opens a screen of the Mini App; null for none.</summary>
    public string? ButtonText { get; set; }

    /// <summary>The screen the button opens ("reconcile", "reports"); the Worker knows the app's address.</summary>
    public string? ButtonScreen { get; set; }

    /// <summary>Adds a button that opens <paramref name="screen"/> of the Mini App.</summary>
    public OutboxMessage WithButton(string text, string screen)
    {
        ButtonText = text.Length > MaxButtonTextLength ? text[..MaxButtonTextLength] : text;
        ButtonScreen = screen;
        return this;
    }

    public static OutboxMessage Create(long userId, string kind, string text, DateTime nowUtc) => new()
    {
        UserId = userId,
        Kind = kind,
        Text = text.Length > MaxTextLength ? text[..MaxTextLength] : text,
        CreatedAtUtc = nowUtc,
        NextAttemptAtUtc = nowUtc
    };
}
