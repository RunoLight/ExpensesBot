using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>Where one new entry should go, as asked in the bot ("лично 500 кофе").</summary>
public enum WalletChoice
{
    /// <summary>The user's default wallet, or personal when there is none.</summary>
    Default,

    Personal,

    /// <summary>The default wallet, or the first wallet the user belongs to.</summary>
    Shared
}

/// <summary>
/// The wallet new entries go into. For a couple with a family budget almost
/// everything is shared, so the first wallet a user creates or joins becomes
/// the default; personal entries are the exception, picked per entry.
/// </summary>
public static class DefaultWallet
{
    /// <summary>The wallet id for a new entry, or null for personal.</summary>
    public static async Task<long?> ResolveAsync(ExpensesDbContext db, long userId, WalletChoice choice, CancellationToken ct)
    {
        if (choice == WalletChoice.Personal)
            return null;

        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.DefaultWalletId,
                IsMember = u.DefaultWalletId != null && db.WalletMembers.Any(m => m.WalletId == u.DefaultWalletId && m.UserId == u.Id)
            })
            .FirstOrDefaultAsync(ct);

        if (user is { IsMember: true })
            return user.DefaultWalletId;

        if (choice == WalletChoice.Default)
            return null;

        return await db.WalletMembers
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.JoinedAtUtc)
            .Select(m => (long?)m.WalletId)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Sets the default; null means personal. False when the user isn't a member of that wallet.</summary>
    public static async Task<bool> SetAsync(ExpensesDbContext db, long userId, long? walletId, CancellationToken ct)
    {
        if (walletId is { } id && !await db.WalletMembers.AnyAsync(m => m.WalletId == id && m.UserId == userId, ct))
            return false;

        var updated = await db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultWalletId, walletId), ct);

        return updated > 0;
    }

    /// <summary>Makes <paramref name="walletId"/> the default unless the user already has one; true when it did.</summary>
    public static async Task<bool> SetIfUnsetAsync(ExpensesDbContext db, long userId, long walletId, CancellationToken ct) =>
        await db.Users
            .Where(u => u.Id == userId && u.DefaultWalletId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultWalletId, walletId), ct) > 0;

    /// <summary>After leaving a wallet: new entries stop going into it.</summary>
    public static Task ClearAsync(ExpensesDbContext db, long userId, long walletId, CancellationToken ct) =>
        db.Users
            .Where(u => u.Id == userId && u.DefaultWalletId == walletId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultWalletId, (long?)null), ct);
}
