using ExpensesBot.Api.Contracts.Transactions;

namespace ExpensesBot.Api.Contracts.Capture;

/// <param name="Text">The SMS or push as the bank sent it.</param>
/// <param name="RecordDuplicate">Record it even when an entry like it already exists.</param>
/// <param name="ReconcileBalance">When the message reports a balance, set the card's account to it.</param>
/// <param name="Notify">Tell the user in the bot what was recorded (default true).</param>
public sealed record CaptureBankMessageRequest(string Text, bool RecordDuplicate = false, bool ReconcileBalance = false, bool Notify = true);

/// <summary>A card payment from the phone's own automation (Apple Pay in Shortcuts), field by field.</summary>
/// <param name="Amount">As the phone formats it: "₽1,500.00", "1 500,00 ₽", "AMD 5,000"; without a currency the entry currency is used.</param>
/// <param name="Merchant">Where it was paid; becomes the note and picks the category used last time.</param>
/// <param name="Card">The card's name in Wallet or its last four digits; picks the account.</param>
/// <param name="Income">A refund or a top-up rather than a payment.</param>
public sealed record CapturePaymentRequest(string Amount, string? Merchant = null, string? Card = null, bool Income = false,
    bool RecordDuplicate = false, bool Notify = true);

/// <summary>A photo of a receipt (the Android app's "Share" target).</summary>
/// <param name="Image">The JPEG/PNG/WebP file in base64, up to 10 MB.</param>
public sealed record CaptureReceiptRequest(string Image, bool RecordDuplicate = false, bool Notify = true);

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
