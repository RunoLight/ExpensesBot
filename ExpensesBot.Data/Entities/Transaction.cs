namespace ExpensesBot.Data.Entities;

public enum TransactionType
{
    Expense = 0,
    Income = 1
}

public sealed class Transaction
{
    public const int MaxIdempotencyKeyLength = 64;

    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? CategoryId { get; set; }

    public Category? Category { get; set; }

    public TransactionType Type { get; set; } = TransactionType.Expense;

    /// <summary>Amount in minor units (cents, luma): 1 500.00 AMD is 150000.</summary>
    public long AmountMinor { get; set; }

    public string Currency { get; set; } = "AMD";

    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public string? Note { get; set; }

    /// <summary>Shared wallet the transaction was recorded into, if any.</summary>
    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    /// <summary>The Mini App, the bot, a recurring rule or an import: for usage statistics.</summary>
    public TransactionSource Source { get; set; }

    /// <summary>The account the money came from or went to, if recorded.</summary>
    public long? AccountId { get; set; }

    public Account? Account { get; set; }

    /// <summary>The regular payment that recorded it (on schedule or paid early); null for anything else.</summary>
    public long? RecurringTransactionId { get; set; }

    /// <summary>
    /// Which of the rule's dates it pays, also when paid early. Unique per rule: a payment can't be
    /// recorded twice, whoever records it. Null for anything else and for entries from before this was kept.
    /// </summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>For a debt's payment: how much of it paid the debt down, so deleting it can give that back.</summary>
    public long? PrincipalMinor { get; set; }

    /// <summary>
    /// Client-supplied Idempotency-Key the transaction was created with. Unique per
    /// user, so a retried or double-submitted request finds this row instead of
    /// creating a second one.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    public List<TransactionTag> TransactionTags { get; set; } = [];
}