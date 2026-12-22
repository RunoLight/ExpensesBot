namespace ExpensesBot.Data.Entities;

public enum ReserveKind
{
    /// <summary>A bill that comes once in a while: insurance, a car service, a subscription paid yearly.</summary>
    Payment = 0,

    /// <summary>A thing that wears out and will be bought again: a laptop, a phone, a car's tyres.</summary>
    Replacement = 1
}

/// <summary>
/// Money set aside every month for an expense that comes once in a while (a sinking
/// fund): 120 000 for insurance every 12 months is 10 000 a month, so the payment is
/// ready when it is due. Setting aside only earmarks money; with <see cref="AccountId"/>
/// it also lies in a savings account. Personal, or with <see cref="WalletId"/> a shared
/// wallet's (every member sees it and sets aside for it).
/// </summary>
public sealed class Reserve : IVersioned
{
    public const int MaxNameLength = 80;
    public const int MaxIntervalMonths = 120;

    public long Id { get; set; }

    /// <summary>Who created it; for a wallet's reserve any member may change it.</summary>
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public string Name { get; set; } = string.Empty;

    public ReserveKind Kind { get; set; }

    /// <summary>The expected payment (or the price of the replacement), in minor units.</summary>
    public long AmountMinor { get; set; }

    public string Currency { get; set; } = Currencies.Default;

    /// <summary>How often the payment comes (12 for yearly) or how long the thing lasts.</summary>
    public int IntervalMonths { get; set; } = 12;

    /// <summary>When the next payment is due (or the thing should be replaced).</summary>
    public DateOnly NextDueDate { get; set; }

    /// <summary>Set aside so far, in <see cref="Currency"/>.</summary>
    public long SavedMinor { get; set; }

    /// <summary>The category the payment is recorded in.</summary>
    public long? CategoryId { get; set; }

    public Category? Category { get; set; }

    /// <summary>The savings account the money lies in; setting aside can transfer into it.</summary>
    public long? AccountId { get; set; }

    public Account? Account { get; set; }

    /// <summary>The due date the members were last reminded of, so a reminder goes once per payment.</summary>
    public DateOnly? RemindedForDate { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <inheritdoc />
    public int Version { get; set; }
}
