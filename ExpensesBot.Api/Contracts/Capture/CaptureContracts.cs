using ExpensesBot.Api.Contracts.Transactions;

namespace ExpensesBot.Api.Contracts.Capture;

/// <param name="Text">The SMS or push as the bank sent it.</param>
/// <param name="RecordDuplicate">Record it even when an entry like it already exists.</param>
/// <param name="ReconcileBalance">When the message reports a balance, set the card's account to it.</param>
/// <param name="Notify">Tell the user in the bot what was recorded (default true).</param>
public sealed record CaptureBankMessageRequest(string Text, bool RecordDuplicate = false, bool ReconcileBalance = false, bool Notify = true);

/// <param name="Status">"created", "duplicate" (nothing recorded; see <paramref name="DuplicateOfId"/>) or "not_understood".</param>
/// <param name="Parsed">What was read from the message.</param>
/// <param name="Reconciled">The account was set to the balance the bank reported.</param>
public sealed record CaptureResponse(
    string Status,
    TransactionResponse? Transaction,
    long? DuplicateOfId,
    ParsedBankMessage? Parsed,
    bool Reconciled = false);

public sealed record ParsedBankMessage(
    long AmountMinor,
    string? Currency,
    TransactionType Type,
    string? Merchant,
    string? CardSuffix,
    long? BalanceMinor,
    DateTime? OccurredAt,
    string? Bank,
    long? AccountId);
