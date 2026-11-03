namespace ExpensesBot.Client.Models;

public enum TransactionType
{
    Expense = 0,
    Income = 1
}

public sealed record TransactionDto(
    long Id,
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? CategoryName,
    DateTime OccurredAtUtc,
    DateTime CreatedAtUtc,
    string? Note,
    TransactionType Type,
    List<TransactionTagDto>? TransactionTags = null,
    long? WalletId = null,
    long? ConvertedAmountMinor = null,
    string? ConvertedCurrency = null,
    long? AuthorId = null,
    string? AuthorName = null,
    string? CategoryIcon = null,
    long? AccountId = null);
