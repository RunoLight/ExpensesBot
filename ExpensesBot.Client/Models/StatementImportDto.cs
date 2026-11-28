namespace ExpensesBot.Client.Models;

/// <summary>What the import dialog sends: the file's text, the account, preview or import.</summary>
public sealed record StatementImportForm(string Content, long? AccountId, long? WalletId, bool Commit, bool SkipDuplicates);

public sealed record StatementImportDto(int Total, int New, int Duplicates, int Errors, int Created, List<StatementPreviewRowDto> Rows);

/// <param name="Status">"new", "duplicate" or "error".</param>
public sealed record StatementPreviewRowDto(
    int Line,
    DateTime OccurredAtUtc,
    long AmountMinor,
    string? Currency,
    TransactionType Type,
    string? Description,
    long? CategoryId,
    string? CategoryName,
    string Status,
    string? Error,
    long? DuplicateOfId);
