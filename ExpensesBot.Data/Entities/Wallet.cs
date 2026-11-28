namespace ExpensesBot.Data.Entities;

public enum WalletRole
{
    Owner = 1,
    Member = 2
}

/// <summary>
/// A shared wallet (family budget): transactions recorded into it are visible
/// to every member. Each transaction still belongs to the member who recorded
/// it, so only the author can edit or delete it, and it stays in the author's
/// personal history and statistics too.
/// </summary>
public sealed class Wallet
{
    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>Code that lets someone join (also used in t.me/bot?start=join_CODE links).</summary>
    public string InviteCode { get; set; } = string.Empty;

    /// <summary>
    /// Members may edit and delete each other's entries in the wallet (a couple
    /// fixing a typo); otherwise only the author can. The owner decides.
    /// </summary>
    public bool MembersEditAll { get; set; } = true;

    /// <summary>
    /// Spending is split between the members by their shares, and the app keeps count of who owes
    /// whom. Off by default: many families keep one pot and don't count.
    /// </summary>
    public bool SplitEnabled { get; set; }

    /// <summary>The day the count starts: spending before it isn't split (it was settled some other way).</summary>
    public DateOnly? SplitSince { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public List<WalletMember> Members { get; set; } = [];
}

public sealed class WalletMember
{
    public long WalletId { get; set; }

    public Wallet Wallet { get; set; } = null!;

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public WalletRole Role { get; set; } = WalletRole.Member;

    public DateTime JoinedAtUtc { get; set; }

    /// <summary>The member's part of the shared spending, relative to the others' (1 and 1 = halves, 3 and 2 = 60/40).</summary>
    public int ShareWeight { get; set; } = 1;
}

/// <summary>
/// One member paid another back: "I sent Arina 15 000 for the groceries". It evens out the
/// count of a split wallet and is not spending — it moves no money in the books.
/// </summary>
public sealed class WalletSettlement
{
    public long Id { get; set; }

    public long WalletId { get; set; }

    public Wallet Wallet { get; set; } = null!;

    public long FromUserId { get; set; }

    public long ToUserId { get; set; }

    public long AmountMinor { get; set; }

    public string Currency { get; set; } = Currencies.Default;

    public DateTime OccurredAtUtc { get; set; }

    /// <summary>Who recorded it: either side may, and either may take it back.</summary>
    public long CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
