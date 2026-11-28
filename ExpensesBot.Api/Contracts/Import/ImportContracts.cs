using ExpensesBot.Api.Contracts.Transactions;

namespace ExpensesBot.Api.Contracts.Import;

/// <param name="Content">The CSV file's text: a bank statement or the app's own export.</param>
/// <param name="AccountId">The account the statement is of: its currency is the default and every row is recorded to it.</param>
/// <param name="WalletId">The book to import into; the account's book when it has one, else the user's own.</param>
/// <param name="Commit">False shows what would be imported; true imports it.</param>
/// <param name="SkipDuplicates">Leave out rows that look already recorded (true by default).</param>
public sealed record StatementImportRequest(
    string Content,
    long? AccountId = null,
    long? WalletId = null,
    bool Commit = false,
    bool SkipDuplicates = true);

/// <param name="Rows">The first rows with what will happen to each; all of them are counted.</param>
public sealed record StatementImportResponse(
    int Total,
    int New,
    int Duplicates,
    int Errors,
    int Created,
    IReadOnlyList<StatementPreviewRow> Rows);

/// <param name="Status">"new", "duplicate" (an entry like it exists: <paramref name="DuplicateOfId"/>) or "error" (see <paramref name="Error"/>).</param>
/// <param name="Error">"date", "amount" or "currency".</param>
public sealed record StatementPreviewRow(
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
