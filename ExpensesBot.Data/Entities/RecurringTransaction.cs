namespace ExpensesBot.Data.Entities;

public enum RecurrencePattern
{
    None = 0,
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
    Yearly = 4
}

public sealed class RecurringTransaction : IVersioned
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>A shared wallet's (every member sees and edits it, <see cref="UserId"/> created it); null for personal.</summary>
    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public long? CategoryId { get; set; }

    public Category? Category { get; set; }

    public TransactionType Type { get; set; } = TransactionType.Expense;

    public long AmountMinor { get; set; }

    public string Currency { get; set; } = "AMD";

    public string? Note { get; set; }

    public RecurrencePattern Pattern { get; set; } = RecurrencePattern.Monthly;

    /// <summary>
    /// The first date it records on. It also fixes the day: a monthly rule started on the
    /// 15th records on every 15th, a yearly one on the same day and month every year.
    /// </summary>
    public DateOnly StartDate { get; set; }

    /// <summary>Records every this many periods: 3 with <see cref="Pattern"/> Monthly is once a quarter.</summary>
    public int Interval { get; set; } = 1;

    /// <summary>The date it records on next (see <see cref="PaymentSchedule"/>).</summary>
    public DateOnly NextRunDate { get; set; }

    /// <summary>How many times it records in all (30 loan payments); null for no limit.</summary>
    public int? MaxOccurrences { get; set; }

    /// <summary>It records for the last time on or before this date; null for no end date.</summary>
    public DateOnly? EndDate { get; set; }

    /// <summary>The account each entry is recorded to; null for none.</summary>
    public long? AccountId { get; set; }

    public Account? Account { get; set; }

    /// <summary>The debt this is the regular payment of: each payment lowers its balance.</summary>
    public long? LiabilityId { get; set; }

    public Liability? Liability { get; set; }

    /// <summary>How many times it has recorded (on schedule or paid early from the app).</summary>
    public int TimesExecuted { get; set; }

    public DateTime LastExecutedAtUtc { get; set; } = DateTime.MinValue;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <inheritdoc />
    public int Version { get; set; }
}
