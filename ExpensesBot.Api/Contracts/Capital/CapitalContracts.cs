namespace ExpensesBot.Api.Contracts.Capital;

/// <summary>
/// What a book owns and owes, in the viewer's display currency at today's rate.
/// </summary>
/// <param name="AccountsMinor">Money in accounts that aren't archived.</param>
/// <param name="AssetsMinor">The latest valuations of assets.</param>
/// <param name="LiabilitiesMinor">Still owed, as a positive amount.</param>
/// <param name="NetWorthMinor">Accounts plus assets minus liabilities.</param>
/// <param name="MonthlyPaymentsMinor">The regular payments of the open debts, a month.</param>
/// <param name="History">Net worth at the end of each month (the current one so far), oldest first.</param>
public sealed record CapitalResponse(
    string Currency,
    long AccountsMinor,
    long AssetsMinor,
    long LiabilitiesMinor,
    long NetWorthMinor,
    long MonthlyPaymentsMinor,
    IReadOnlyList<AssetResponse> Assets,
    IReadOnlyList<LiabilityResponse> Liabilities,
    IReadOnlyList<NetWorthPoint> History,
    bool UsesFallbackRates);

public sealed record NetWorthPoint(DateOnly Month, long AccountsMinor, long AssetsMinor, long LiabilitiesMinor, long NetWorthMinor);

/// <param name="Kind">"realestate", "vehicle", "investment", "valuables" or "other".</param>
/// <param name="ValueMinor">The latest valuation, in the asset's currency.</param>
/// <param name="ValueDate">The day of the latest valuation.</param>
/// <param name="ChangeMinor">Since the valuation before it; null with only one.</param>
/// <param name="Security">For a security held by ticker: units, cost, price and the next payout.</param>
public sealed record AssetResponse(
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
    HoldingResponse? Security = null);

/// <param name="CostMinor">What the units held cost.</param>
/// <param name="GainMinor">Value minus cost: positive is a paper profit.</param>
/// <param name="Price">One unit's latest price; null until the exchange answered.</param>
/// <param name="NextPayoutMinor">The next dividend or coupon for all the units held, before tax.</param>
public sealed record HoldingResponse(
    string Ticker,
    decimal Quantity,
    long CostMinor,
    long GainMinor,
    decimal? Price,
    DateOnly? PriceDate,
    string? Market,
    DateOnly? NextPayoutDate,
    decimal? NextPayoutPerUnit,
    long? NextPayoutMinor);

/// <summary>What the Moscow Exchange says about a ticker.</summary>
public sealed record SecurityResponse(
    string Ticker,
    string Name,
    string Market,
    string Currency,
    decimal Price,
    DateOnly PriceDate,
    DateOnly? NextPayoutDate,
    decimal? NextPayout);

/// <param name="Quantity">Units bought (positive) or sold (negative).</param>
/// <param name="AmountMinor">What was paid or received for them in all, fees included, in the asset's currency.</param>
/// <param name="AccountId">The account the money left or came to; nothing is recorded when omitted.</param>
public sealed record TradeRequest(decimal Quantity, long AmountMinor, long? AccountId = null, DateOnly? Date = null);

/// <param name="AmountMinor">What arrived, after tax, in the asset's currency.</param>
public sealed record PayoutRequest(long AmountMinor, long? AccountId = null, DateOnly? Date = null);

/// <param name="RealizedGainMinor">For a sale: what it brought minus what the sold units cost.</param>
public sealed record TradeResponse(AssetResponse Asset, long? RealizedGainMinor);

/// <param name="TransactionId">The income entry recorded.</param>
public sealed record PayoutResponse(long TransactionId);

public sealed record AssetValuationResponse(long Id, DateOnly Date, long ValueMinor, string? Note);

/// <param name="ValueMinor">What it is worth today.</param>
/// <param name="Date">The day of the valuation; today when omitted.</param>
/// <param name="Ticker">A Moscow Exchange ticker: the asset becomes an investment valued at the exchange's price.</param>
/// <param name="Quantity">Units held, with a ticker.</param>
/// <param name="CostMinor">What they cost in all, with a ticker; their value today when omitted.</param>
public sealed record CreateAssetRequest(
    string? Name,
    string? Kind,
    string Currency,
    long ValueMinor,
    long? WalletId = null,
    DateOnly? Date = null,
    string? Ticker = null,
    decimal? Quantity = null,
    long? CostMinor = null);

public sealed record UpdateAssetRequest(string? Name, string? Kind, bool IsArchived = false);

/// <summary>A new valuation; one on the same day replaces it.</summary>
public sealed record ValueAssetRequest(long ValueMinor, DateOnly? Date = null, string? Note = null);

/// <param name="Kind">"mortgage", "loan", "creditcard" or "other".</param>
/// <param name="BalanceMinor">Still owed, in the debt's currency.</param>
/// <param name="PaidPercent">How much of the borrowed amount is repaid.</param>
/// <param name="NextPaymentDate">The next regular payment; null without a payment.</param>
/// <param name="PaymentsLeft">Payments of the current size until it is repaid; null when they don't cover the interest.</param>
/// <param name="PayoffDate">The month of the last payment at this pace.</param>
/// <param name="RecurringId">The regular payment in the plan.</param>
public sealed record LiabilityResponse(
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
    long? WalletId);

/// <param name="PrincipalMinor">The amount borrowed.</param>
/// <param name="AnnualRate">Yearly interest in percent.</param>
/// <param name="TermMonths">The term in months.</param>
/// <param name="FirstPaymentDate">The first payment; its day is the day of every payment.</param>
/// <param name="MonthlyPaymentMinor">The payment; the annuity payment for the term when omitted.</param>
/// <param name="BalanceMinor">Still owed today; for a loan taken earlier, computed from the payments already made when omitted.</param>
/// <param name="AddPayment">Add the monthly payment to the plan as a regular payment (default true).</param>
/// <param name="AccountId">The account the payment is recorded to.</param>
/// <param name="CategoryId">The payment's category; a new category named after the debt when omitted.</param>
public sealed record CreateLiabilityRequest(
    string? Name,
    string? Kind,
    string Currency,
    long PrincipalMinor,
    decimal AnnualRate,
    int TermMonths,
    DateOnly FirstPaymentDate,
    long? MonthlyPaymentMinor = null,
    long? BalanceMinor = null,
    bool AddPayment = true,
    long? AccountId = null,
    long? CategoryId = null,
    long? WalletId = null);

/// <summary>Name, kind and rate; a new balance (from the bank) keeps the payment and recounts the term.</summary>
public sealed record UpdateLiabilityRequest(
    string? Name,
    string? Kind,
    decimal AnnualRate,
    long? BalanceMinor = null,
    long? MonthlyPaymentMinor = null,
    bool IsClosed = false);

/// <param name="Mode">"term" keeps the payment and shortens the term; "payment" keeps the term and lowers the payment.</param>
/// <param name="FromAccountId">The account the money left; it is recorded there as an outgoing transfer.</param>
public sealed record RepayLiabilityRequest(
    long AmountMinor,
    string? Mode = "term",
    long? FromAccountId = null);

public sealed record LiabilityScheduleRow(DateOnly Date, long PaymentMinor, long InterestMinor, long PrincipalMinor, long BalanceAfterMinor);

/// <param name="TotalInterestMinor">Interest still to pay at this pace.</param>
public sealed record LiabilityScheduleResponse(
    IReadOnlyList<LiabilityScheduleRow> Rows,
    long TotalInterestMinor,
    string Currency);
