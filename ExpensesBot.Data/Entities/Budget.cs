namespace ExpensesBot.Data.Entities;

public enum BudgetPeriod
{
    /// <summary>From <see cref="Budget.StartDateUtc"/> to <see cref="Budget.EndDateUtc"/>, once.</summary>
    Custom = 0,

    /// <summary>The same limit every calendar month, starting again on the 1st.</summary>
    Monthly = 1
}

public sealed class Budget
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>A shared wallet's (every member sees and edits it, <see cref="UserId"/> created it); null for personal.</summary>
    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public long? CategoryId { get; set; }

    public Category? Category { get; set; }

    public long AmountMinor { get; set; }

    public string Currency { get; set; } = "AMD";

    public DateTime StartDateUtc { get; set; } = DateTime.UtcNow;

    public DateTime EndDateUtc { get; set; }

    /// <summary>A monthly budget counts the current month only; its dates bound the months it runs in.</summary>
    public BudgetPeriod Period { get; set; } = BudgetPeriod.Custom;

    /// <summary>The end of a budget that repeats until deleted.</summary>
    public static readonly DateTime NoEnd = new(9999, 12, 31, 23, 59, 59, DateTimeKind.Utc);

    /// <summary>
    /// The days it counts expenses in at <paramref name="nowUtc"/>: its own dates, or for a
    /// monthly budget the calendar month (cut to its dates in its first and last month).
    /// </summary>
    public (DateTime Start, DateTime End) WindowAt(DateTime nowUtc)
    {
        if (Period != BudgetPeriod.Monthly)
            return (StartDateUtc, EndDateUtc);

        var monthStart = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var monthEnd = monthStart.AddMonths(1).AddTicks(-1);
        return (monthStart < StartDateUtc ? StartDateUtc : monthStart, monthEnd > EndDateUtc ? EndDateUtc : monthEnd);
    }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
