namespace ExpensesBot.Api.Contracts.Transactions;

public sealed record TransactionTagResponse(
    long TransactionId,
    long TagId);

public sealed record TransactionResponse(
    long Id,
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? CategoryName,
    DateTime OccurredAtUtc,
    DateTime CreatedAtUtc,
    string? Note,
    TransactionType Type,
    List<TransactionTagResponse> TransactionTags,
    long? WalletId = null,
    long? ConvertedAmountMinor = null,
    string? ConvertedCurrency = null,
    long? AuthorId = null,
    string? AuthorName = null,
    string? CategoryIcon = null,
    long? AccountId = null);

public sealed record BulkError(
    int Index,
    string Error);

public sealed record BulkCreateResponse(
    List<TransactionResponse> Created,
    List<BulkError> Errors,
    int TotalCreated,
    int TotalErrors);
