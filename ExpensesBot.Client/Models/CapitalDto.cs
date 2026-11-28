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
    long? WalletId)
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
