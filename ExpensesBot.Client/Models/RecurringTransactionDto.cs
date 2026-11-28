namespace ExpensesBot.Client.Models;

/// <param name="StartDate">The first payment; it fixes the day of the month (or of the year).</param>
/// <param name="NextRunDate">The date it records on next.</param>
/// <param name="LastDate">The last payment; null when it runs until stopped.</param>
/// <param name="RemainingOccurrences">Payments still to come, counting the next one; null without an end.</param>
/// <param name="LiabilityId">The loan or mortgage it pays off.</param>
public sealed record RecurringTransactionDto(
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
    TransactionType Type = TransactionType.Expense,
    long? WalletId = null,
    long? AccountId = null,
    long? LiabilityId = null,
    int Interval = 1);
