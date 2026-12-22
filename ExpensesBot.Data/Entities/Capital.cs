namespace ExpensesBot.Data.Entities;

public enum AssetKind
{
    RealEstate = 0,
    Vehicle = 1,
    Investment = 2,
    Valuables = 3,
    Other = 4
}

/// <summary>
/// Something owned that isn't money in an account: a flat, a car, shares, gold. Its worth
/// is the latest <see cref="AssetValuation"/>; the history of valuations shows how it changed.
/// Personal, or with <see cref="WalletId"/> a shared wallet's.
/// </summary>
public sealed class Asset : IVersioned
{
    public const int MaxNameLength = 80;

    public long Id { get; set; }

    /// <summary>Who added it; for a wallet's asset any member may change it.</summary>
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public string Name { get; set; } = string.Empty;

    public AssetKind Kind { get; set; }

    /// <summary>The currency its valuations are in.</summary>
    public string Currency { get; set; } = Currencies.Default;

    /// <summary>Sold or written off: kept in the history, left out of the net worth.</summary>
    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <inheritdoc />
    public int Version { get; set; }

    public List<AssetValuation> Valuations { get; set; } = [];

    public const int MaxTickerLength = 20;

    /// <summary>
    /// A security traded on the Moscow Exchange (SBER, SU26238RMFS4, TMOS): its price comes from
    /// there and the asset is revalued by itself. Null for anything valued by hand.
    /// </summary>
    public string? Ticker { get; set; }

    /// <summary>How many shares, bonds or fund units are held (with a ticker).</summary>
    public decimal Quantity { get; set; }

    /// <summary>What the units held cost, in the asset's currency: buys add, sells take their share away.</summary>
    public long CostMinor { get; set; }
}

/// <summary>
/// The last known price of a security on the Moscow Exchange and its next payout (a dividend or a
/// coupon). One per ticker, shared by everyone who holds it; refreshed by the Worker.
/// </summary>
public sealed class SecurityQuote
{
    public long Id { get; set; }

    public string Ticker { get; set; } = string.Empty;

    /// <summary>The exchange's short name: "Сбербанк", "ОФЗ 26238".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>"shares", "bonds" — bonds pay coupons, the rest dividends.</summary>
    public string Market { get; set; } = string.Empty;

    public string Board { get; set; } = string.Empty;

    public string Currency { get; set; } = Currencies.Default;

    /// <summary>One unit's price; for a bond its clean price plus the accrued coupon.</summary>
    public decimal Price { get; set; }

    public DateOnly PriceDate { get; set; }

    public DateOnly? NextPayoutDate { get; set; }

    /// <summary>The next dividend or coupon per unit, in <see cref="Currency"/>.</summary>
    public decimal? NextPayout { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>What an asset was worth on a day; one per asset and day.</summary>
public sealed class AssetValuation
{
    public const int MaxNoteLength = 200;

    public long Id { get; set; }

    public long AssetId { get; set; }

    public Asset Asset { get; set; } = null!;

    public DateOnly Date { get; set; }

    public long ValueMinor { get; set; }

    public string? Note { get; set; }
}

public enum LiabilityKind
{
    Mortgage = 0,
    Loan = 1,
    CreditCard = 2,
    Other = 3
}

/// <summary>
/// Money owed: a mortgage, a loan, a credit card, a debt to a friend. The balance is what
/// is still owed; a regular payment (a <see cref="RecurringTransaction"/> with
/// <see cref="RecurringTransaction.LiabilityId"/>) lowers it by its principal part every
/// month, and an early repayment lowers it at once, shortening the term or the payment.
/// </summary>
public sealed class Liability : IVersioned
{
    public const int MaxNameLength = 80;
    public const decimal MaxAnnualRate = 200m;

    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public string Name { get; set; } = string.Empty;

    public LiabilityKind Kind { get; set; } = LiabilityKind.Loan;

    public string Currency { get; set; } = Currencies.Default;

    /// <summary>The amount borrowed.</summary>
    public long PrincipalMinor { get; set; }

    /// <summary>The yearly interest rate in percent (12.5 for 12.5%).</summary>
    public decimal AnnualRate { get; set; }

    /// <summary>The term in months, from the first payment.</summary>
    public int TermMonths { get; set; }

    /// <summary>The first monthly payment; its day is the day of every payment.</summary>
    public DateOnly FirstPaymentDate { get; set; }

    /// <summary>The monthly payment; 0 for a debt without a schedule.</summary>
    public long MonthlyPaymentMinor { get; set; }

    /// <summary>Still owed.</summary>
    public long BalanceMinor { get; set; }

    /// <summary>The day <see cref="BalanceMinor"/> was last set or changed.</summary>
    public DateOnly BalanceDate { get; set; }

    /// <summary>Paid off (or forgiven): kept for the history, out of the net worth.</summary>
    public bool IsClosed { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <inheritdoc />
    public int Version { get; set; }
}

/// <summary>
/// The net worth of one book (a user's personal one or a wallet's) in one month, kept so
/// its history can be drawn: the last values of the month win. Stored in
/// <see cref="Currencies.Default"/> at the rate of <see cref="UpdatedAtUtc"/>.
/// </summary>
public sealed class NetWorthSnapshot
{
    public long Id { get; set; }

    /// <summary>"u:12" for a user's personal book, "w:3" for a wallet's.</summary>
    public string BookKey { get; set; } = string.Empty;

    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; set; }

    public long AccountsMinor { get; set; }

    public long AssetsMinor { get; set; }

    /// <summary>Owed, as a positive amount.</summary>
    public long LiabilitiesMinor { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public long NetWorthMinor => AccountsMinor + AssetsMinor - LiabilitiesMinor;

    public static string KeyFor(long userId, long? walletId) =>
        walletId is { } wallet ? $"w:{wallet}" : $"u:{userId}";
}
