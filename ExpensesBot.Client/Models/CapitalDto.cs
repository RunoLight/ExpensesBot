namespace ExpensesBot.Client.Models;

/// <summary>What a book owns and owes, in the display currency at today's rate.</summary>
public sealed record CapitalDto(
    string Currency,
    long AccountsMinor,
    long AssetsMinor,
    long LiabilitiesMinor,
    long NetWorthMinor,
    long MonthlyPaymentsMinor,
    List<AssetDto> Assets,
    List<LiabilityDto> Liabilities,
    List<NetWorthPointDto> History,
    bool UsesFallbackRates)
{
    public static CapitalDto Empty(string currency) => new(currency, 0, 0, 0, 0, 0, [], [], [], false);
}

public sealed record NetWorthPointDto(DateOnly Month, long AccountsMinor, long AssetsMinor, long LiabilitiesMinor, long NetWorthMinor);

/// <param name="Kind">"realestate", "vehicle", "investment", "valuables" or "other".</param>
public sealed record AssetDto(
    long Id,
    string Name,
    string Kind,
    string Currency,
    long ValueMinor,
    long DisplayValueMinor,
    DateOnly? ValueDate,
    long? ChangeMinor,
    bool IsArchived,
    long? WalletId,
    HoldingDto? Security = null)
{
    public string Icon => Kind switch
    {
        "realestate" => "🏠",
        "vehicle" => "🚗",
        "investment" => "📈",
        "valuables" => "💎",
        _ => "📦"
    };
}

/// <summary>Shares, bonds or fund units held by ticker, valued at the Moscow Exchange's price.</summary>
public sealed record HoldingDto(
    string Ticker,
    decimal Quantity,
    long CostMinor,
    long GainMinor,
    decimal? Price,
    DateOnly? PriceDate,
    string? Market,
    DateOnly? NextPayoutDate,
    decimal? NextPayoutPerUnit,
    long? NextPayoutMinor)
{
    public bool IsBond => Market == "bonds";

    /// <summary>The gain as a percent of the cost; null without a cost.</summary>
    public double? GainPercent => CostMinor > 0 ? 100.0 * GainMinor / CostMinor : null;
}

public sealed record SecurityDto(
    string Ticker,
    string Name,
    string Market,
    string Currency,
    decimal Price,
    DateOnly PriceDate,
    DateOnly? NextPayoutDate,
    decimal? NextPayout);

/// <param name="Quantity">Units bought (positive) or sold (negative).</param>
public sealed record HoldingTrade(long AssetId, decimal Quantity, long AmountMinor, long? AccountId);

/// <summary>A dividend, coupon or rent that arrived.</summary>
public sealed record AssetPayout(long AssetId, long AmountMinor, long? AccountId);

public sealed record TradeResultDto(AssetDto Asset, long? RealizedGainMinor);

/// <param name="Kind">"mortgage", "loan", "creditcard" or "other".</param>
public sealed record LiabilityDto(
    long Id,
    string Name,
    string Kind,
    string Currency,
    long PrincipalMinor,
    decimal AnnualRate,
    int TermMonths,
    DateOnly FirstPaymentDate,
    long MonthlyPaymentMinor,
    long BalanceMinor,
    long DisplayBalanceMinor,
    DateOnly BalanceDate,
    double PaidPercent,
    DateOnly? NextPaymentDate,
    int? PaymentsLeft,
    DateOnly? PayoffDate,
    long? RecurringId,
    long? AccountId,
    bool IsClosed,
    long? WalletId)
{
    public string Icon => Kind switch
    {
        "mortgage" => "🏠",
        "creditcard" => "💳",
        "loan" => "🏦",
        _ => "🤝"
    };
}

public sealed record LiabilityScheduleRowDto(DateOnly Date, long PaymentMinor, long InterestMinor, long PrincipalMinor, long BalanceAfterMinor);

public sealed record LiabilityScheduleDto(List<LiabilityScheduleRowDto> Rows, long TotalInterestMinor, string Currency);

public sealed class AssetForm
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "realestate";
    public string Currency { get; set; } = "AMD";
    public double Value { get; set; }
    public bool Archived { get; set; }

    /// <summary>A Moscow Exchange ticker, for an investment valued at the exchange's price.</summary>
    public string Ticker { get; set; } = "";

    public double Quantity { get; set; }

    /// <summary>What the units cost in all; 0 takes today's value.</summary>
    public double Cost { get; set; }

    public bool ByTicker => Kind == "investment" && !string.IsNullOrWhiteSpace(Ticker);

    public static AssetForm From(AssetDto asset) => new()
    {
        Name = asset.Name,
        Kind = asset.Kind,
        Currency = asset.Currency,
        Value = asset.ValueMinor / 100.0,
        Archived = asset.IsArchived
    };
}

public sealed class LiabilityForm
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "loan";
    public string Currency { get; set; } = "AMD";

    /// <summary>The amount borrowed.</summary>
    public double Principal { get; set; }

    /// <summary>Yearly interest, percent.</summary>
    public double AnnualRate { get; set; }

    public int TermMonths { get; set; } = 12;

    /// <summary>The first payment; its day is the day of every payment.</summary>
    public DateTime FirstPayment { get; set; } = DateTime.Today.AddMonths(1);

    /// <summary>The payment from the bank; 0 lets the server count the annuity payment.</summary>
    public double Payment { get; set; }

    /// <summary>Still owed today, from the bank; 0 counts it from the payments already made.</summary>
    public double Balance { get; set; }

    /// <summary>Put the monthly payment in the plan as a regular payment.</summary>
    public bool AddPayment { get; set; } = true;

    public long? AccountId { get; set; }

    public bool Closed { get; set; }

    public static LiabilityForm From(LiabilityDto debt) => new()
    {
        Name = debt.Name,
        Kind = debt.Kind,
        Currency = debt.Currency,
        Principal = debt.PrincipalMinor / 100.0,
        AnnualRate = (double)debt.AnnualRate,
        TermMonths = debt.TermMonths,
        FirstPayment = debt.FirstPaymentDate.ToDateTime(TimeOnly.MinValue),
        Payment = debt.MonthlyPaymentMinor / 100.0,
        Balance = debt.BalanceMinor / 100.0,
        AccountId = debt.AccountId,
        Closed = debt.IsClosed
    };
}

/// <param name="Mode">"term" (shorter term) or "payment" (lower payment).</param>
public sealed record LiabilityRepayment(long LiabilityId, long AmountMinor, string Mode, long? FromAccountId);

/// <summary>An asset or a debt being edited.</summary>
public sealed record AssetUpdate(long AssetId, AssetForm Form);

public sealed record LiabilityUpdate(long LiabilityId, LiabilityForm Form);
