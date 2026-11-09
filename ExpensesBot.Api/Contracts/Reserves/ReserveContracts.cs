namespace ExpensesBot.Api.Contracts.Reserves;

/// <param name="Kind">"payment" (a bill that comes once in a while) or "replacement" (a thing that wears out).</param>
/// <param name="IntervalMonths">How often the payment comes, or how long the thing lasts.</param>
/// <param name="SavedMinor">Already set aside, if the user starts with some.</param>
/// <param name="CategoryId">Where the payment is recorded; a new category named after the reserve when omitted.</param>
/// <param name="AccountId">The savings account the money lies in.</param>
public sealed record CreateReserveRequest(
    string? Name,
    string? Kind,
    long AmountMinor,
    string Currency,
    int IntervalMonths,
    DateOnly NextDueDate,
    long SavedMinor = 0,
    long? CategoryId = null,
    long? AccountId = null,
    long? WalletId = null);

/// <summary>Everything but the currency and the book, which the money already set aside is in.</summary>
public sealed record UpdateReserveRequest(
    string? Name,
    string? Kind,
    long AmountMinor,
    int IntervalMonths,
    DateOnly NextDueDate,
    long SavedMinor,
    long? CategoryId = null,
    long? AccountId = null);

/// <param name="AmountMinor">Positive to set aside, negative to take money back out.</param>
/// <param name="FromAccountId">With a reserve's savings account: also transfer the money there from this account.</param>
public sealed record SetAsideRequest(
    long AmountMinor,
    long? FromAccountId = null);

/// <param name="AmountMinor">What the payment actually came to; the planned amount when omitted.</param>
/// <param name="AccountId">Paid from; the reserve's savings account when omitted.</param>
public sealed record PayReserveRequest(
    long? AmountMinor = null,
    long? AccountId = null);

/// <param name="MonthlyEven">The payment spread evenly over its interval.</param>
/// <param name="MonthlyNow">What to set aside this month to be ready by the due date.</param>
/// <param name="MonthlyNowInDisplay"><paramref name="MonthlyNow"/> in the viewer's display currency at today's rate.</param>
/// <param name="Status">"funded", "on-track", "behind" or "due" (within the reminder window and short).</param>
public sealed record ReserveResponse(
    long Id,
    string Name,
    string Kind,
    long AmountMinor,
    string Currency,
    int IntervalMonths,
    DateOnly NextDueDate,
    long SavedMinor,
    long MonthlyEven,
    long MonthlyNow,
    int MonthsLeft,
    int DaysLeft,
    string Status,
    long? CategoryId,
    string? CategoryName,
    string? CategoryIcon,
    long? AccountId,
    string? AccountName,
    long? WalletId,
    long MonthlyNowInDisplay);

/// <summary>Every reserve the user sees, and what to set aside this month in total.</summary>
/// <param name="MonthlyTotal">Sum of this month's set-asides, in <paramref name="Currency"/> (the display currency).</param>
public sealed record ReservesResponse(
    IReadOnlyList<ReserveResponse> Items,
    long MonthlyTotal,
    string Currency);

/// <param name="TransactionId">The expense recorded for the payment.</param>
public sealed record PayReserveResponse(
    long TransactionId,
    ReserveResponse Reserve);
