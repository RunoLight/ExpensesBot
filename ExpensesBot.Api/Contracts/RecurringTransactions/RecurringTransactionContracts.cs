using ExpensesBot.Api.Contracts.Transactions;

namespace ExpensesBot.Api.Contracts.RecurringTransactions;

/// <param name="Pattern">"Daily", "Weekly", "Monthly" or "Yearly".</param>
/// <param name="StartDate">The first payment; it also fixes the day (the 15th of every month).</param>
/// <param name="NextRunDate">The date it records on next.</param>
/// <param name="MaxOccurrences">How many payments in all; null for no limit.</param>
/// <param name="EndDate">No payments after this date; null for none.</param>
/// <param name="LastDate">The last payment, from the count and the end date; null when it runs until stopped.</param>
/// <param name="RemainingOccurrences">Payments still to come, counting the next one; null when it has no end.</param>
/// <param name="AccountId">The account its entries are recorded to.</param>
/// <param name="LiabilityId">The loan or mortgage it pays off, when it is one's payment.</param>
public sealed record RecurringTransactionResponse(
    long Id,
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? CategoryName,
    string? Note,
    string Pattern,
    DateOnly StartDate,
    DateOnly NextRunDate,
    int? MaxOccurrences,
    DateOnly? EndDate,
    DateOnly? LastDate,
    int? RemainingOccurrences,
    int TimesExecuted,
    DateTime LastExecutedAtUtc,
    bool IsActive,
    DateTime CreatedAtUtc,
    TransactionType Type,
    long? WalletId,
    long? AccountId,
    long? LiabilityId = null,
    int Interval = 1);

/// <param name="StartDate">The first payment; one period from today when omitted.</param>
/// <param name="MaxOccurrences">Stop after this many payments (30 for a 30-month loan).</param>
/// <param name="EndDate">Stop after this date.</param>
/// <param name="AccountId">Record each entry to this account.</param>
/// <param name="Interval">Every this many periods: 3 with Monthly is quarterly (1 by default).</param>
public sealed record CreateRecurringTransactionRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? Note,
    string Pattern,
    DateOnly? StartDate = null,
    TransactionType Type = TransactionType.Expense,
    long? WalletId = null,
    int? MaxOccurrences = null,
    DateOnly? EndDate = null,
    long? AccountId = null,
    int Interval = 1);

/// <param name="Pattern">New schedule, or null to keep it.</param>
/// <param name="Type">Expense or income, or null to keep it.</param>
/// <param name="StartDate">A new first date (and day of the month), or null to keep it.</param>
/// <param name="End">"never", "count" (with <paramref name="MaxOccurrences"/>) or "date" (with <paramref name="EndDate"/>); null keeps the end.</param>
/// <param name="AccountId">An account, 0 for none, null to keep it.</param>
public sealed record UpdateRecurringTransactionRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? Note,
    bool IsActive,
    string? Pattern = null,
    TransactionType? Type = null,
    DateOnly? StartDate = null,
    string? End = null,
    int? MaxOccurrences = null,
    DateOnly? EndDate = null,
    long? AccountId = null,
    int? Interval = null);
