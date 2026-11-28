using System.Globalization;

namespace ExpensesBot.Data.Entities;

public enum NotificationKind
{
    DailyReminder = 1,
    WeeklyReport = 2,
    BudgetAlert = 3,
    WalletDigest = 4,
    MonthlyReport = 5,
    PayoutReminder = 6
}

/// <summary>
/// A scheduled notification that has already been sent. The Worker checks this
/// table before sending, so a restart (or a second Worker instance) never sends
/// the same reminder, report or budget alert twice.
/// </summary>
public sealed class NotificationLog
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public NotificationKind Kind { get; set; }

    /// <summary>
    /// What the notification was about: the UTC date (yyyy-MM-dd) for reminders
    /// and weekly reports, the budget id for budget alerts.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>When the notification was queued in the outbox.</summary>
    public DateTime SentAtUtc { get; set; }

    public static string DateKey(DateTime dateUtc) =>
        dateUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string BudgetKey(long budgetId) =>
        budgetId.ToString(CultureInfo.InvariantCulture);

    /// <summary>A monthly budget alerts once a month: "42:2026-11".</summary>
    public static string BudgetKey(Budget budget, DateTime nowUtc) =>
        budget.Period == BudgetPeriod.Monthly
            ? string.Create(CultureInfo.InvariantCulture, $"{budget.Id}:{nowUtc:yyyy-MM}")
            : BudgetKey(budget.Id);

    /// <summary>One wallet's evening digest: "2026-11-02:3".</summary>
    public static string WalletDigestKey(DateTime dateUtc, long walletId) =>
        string.Create(CultureInfo.InvariantCulture, $"{DateKey(dateUtc)}:{walletId}");
}
