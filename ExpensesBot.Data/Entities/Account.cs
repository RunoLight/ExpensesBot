namespace ExpensesBot.Data.Entities;

public enum AccountKind
{
    Cash = 0,
    Card = 1,
    Deposit = 2,
    Other = 3
}

/// <summary>
/// Where money is: a wallet of cash, a card, a deposit. Personal, or with
/// <see cref="WalletId"/> a shared wallet's (every member sees and uses it).
/// The balance is the opening balance plus the income and minus the expenses
/// recorded to the account, plus transfers in and minus transfers out; it is
/// kept in the account's own currency.
/// </summary>
public sealed class Account
{
    public const int MaxNameLength = 60;

    public long Id { get; set; }

    /// <summary>Who created it; for a wallet's account any member may change it.</summary>
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public string Name { get; set; } = string.Empty;

    public AccountKind Kind { get; set; } = AccountKind.Card;

    public string Currency { get; set; } = Currencies.Default;

    /// <summary>The balance before the first entry recorded to it, in minor units.</summary>
    public long OpeningBalanceMinor { get; set; }

    public bool IsArchived { get; set; }

    /// <summary>The card's last four digits, so a bank's message about "*1234" lands on this account.</summary>
    public string? CardSuffix { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// Money moving between accounts, which is neither an expense nor an income:
/// paying off a card, withdrawing cash, exchanging dollars for drams (two
/// amounts in two currencies). With only one side it is a correction of an
/// account's balance (reconciling it with the bank).
/// </summary>
public sealed class Transfer
{
    public const int MaxNoteLength = 200;

    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>Money leaves this account; null for a correction that adds money.</summary>
    public long? FromAccountId { get; set; }

    public Account? FromAccount { get; set; }

    /// <summary>Money arrives here; null for a correction that removes money.</summary>
    public long? ToAccountId { get; set; }

    public Account? ToAccount { get; set; }

    /// <summary>Taken from the source account, in its currency.</summary>
    public long FromAmountMinor { get; set; }

    /// <summary>Put into the target account, in its currency (differs from the first in an exchange).</summary>
    public long ToAmountMinor { get; set; }

    public string? Note { get; set; }

    public DateTime OccurredAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
