namespace ExpensesBot.Data.Entities;

/// <summary>
/// A category of a user's personal entries, or, with <see cref="WalletId"/>, of a
/// shared wallet: then every member records into it and can edit it, and
/// <see cref="UserId"/> is just who created it.
/// </summary>
public sealed class Category
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public long? WalletId { get; set; }

    public Wallet? Wallet { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Icon { get; set; }

    public bool IsArchived { get; set; }
}