using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Categories belong to a "book": a user's personal one (<c>WalletId == null</c>)
/// or a shared wallet's, used by all its members. A transaction takes categories
/// from its own book, so a family sees one "Groceries" rather than one per member.
/// When a transaction changes books, its category follows by name.
/// </summary>
public static class WalletBooks
{
    /// <summary>The categories of one book.</summary>
    public static IQueryable<Category> CategoriesOf(ExpensesDbContext db, long userId, long? walletId) =>
        walletId is { } wallet
            ? db.Categories.Where(c => c.WalletId == wallet)
            : db.Categories.Where(c => c.WalletId == null && c.UserId == userId);

    /// <summary>Every category the user can see: their own and those of their wallets.</summary>
    public static IQueryable<Category> VisibleCategories(ExpensesDbContext db, long userId) =>
        db.Categories.Where(c =>
            (c.WalletId == null && c.UserId == userId) ||
            (c.WalletId != null && db.WalletMembers.Any(m => m.WalletId == c.WalletId && m.UserId == userId)));

    /// <summary>
    /// The category in the target book with the same name as <paramref name="categoryId"/>
    /// (ignoring case), created there with the same icon when it doesn't exist yet.
    /// Null stays null.
    /// </summary>
    public static async Task<long?> MapCategoryAsync(
        ExpensesDbContext db, long? categoryId, long userId, long? targetWalletId, CancellationToken ct)
    {
        if (categoryId is not { } id)
            return null;

        var source = await db.Categories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new { c.Name, c.Icon, c.WalletId, c.UserId })
            .FirstOrDefaultAsync(ct);

        if (source is null)
            return null;

        if (source.WalletId == targetWalletId && (targetWalletId is not null || source.UserId == userId))
            return id;

        var candidates = await CategoriesOf(db, userId, targetWalletId)
            .AsNoTracking()
            .Select(c => new { c.Id, c.Name, c.IsArchived })
            .ToListAsync(ct);

        var match = candidates
            .Where(c => string.Equals(c.Name, source.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.IsArchived)
            .FirstOrDefault();

        if (match is not null)
            return match.Id;

        var created = new Category { UserId = userId, WalletId = targetWalletId, Name = source.Name, Icon = source.Icon };
        db.Categories.Add(created);
        await db.SaveChangesAsync(ct);
        return created.Id;
    }

    /// <summary>A new wallet starts with its creator's active categories.</summary>
    public static async Task SeedAsync(ExpensesDbContext db, long walletId, long creatorUserId, CancellationToken ct)
    {
        var personal = await CategoriesOf(db, creatorUserId, null)
            .AsNoTracking()
            .Where(c => !c.IsArchived)
            .Select(c => new { c.Name, c.Icon })
            .ToListAsync(ct);

        db.Categories.AddRange(personal.Select(c => new Category
        {
            UserId = creatorUserId,
            WalletId = walletId,
            Name = c.Name,
            Icon = c.Icon
        }));

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A member's transactions leave the wallet (they left, were removed, or the
    /// wallet is being deleted): they become personal again, in the member's
    /// own same-named categories.
    /// </summary>
    public static async Task MoveToPersonalAsync(ExpensesDbContext db, long walletId, long memberUserId, CancellationToken ct)
    {
        var categoryIds = await db.Transactions
            .Where(t => t.WalletId == walletId && t.UserId == memberUserId && t.CategoryId != null)
            .Select(t => t.CategoryId!.Value)
            .Distinct()
            .ToListAsync(ct);

        foreach (var categoryId in categoryIds)
        {
            var personal = await MapCategoryAsync(db, categoryId, memberUserId, null, ct);
            await db.Transactions
                .Where(t => t.WalletId == walletId && t.UserId == memberUserId && t.CategoryId == categoryId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.CategoryId, personal), ct);
        }

        await db.Transactions
            .Where(t => t.WalletId == walletId && t.UserId == memberUserId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.WalletId, (long?)null), ct);

        // The payments of the wallet's debts stay with the wallet: the owner takes them over.
        var ownerId = await db.WalletMembers
            .Where(m => m.WalletId == walletId && m.Role == WalletRole.Owner && m.UserId != memberUserId)
            .Select(m => (long?)m.UserId)
            .FirstOrDefaultAsync(ct);
        if (ownerId is { } owner)
        {
            // …but not from the leaving member's own card.
            await db.RecurringTransactions
                .Where(r => r.WalletId == walletId && r.UserId == memberUserId && r.LiabilityId != null &&
                            r.Account != null && r.Account.WalletId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AccountId, (long?)null), ct);
            await db.RecurringTransactions
                .Where(r => r.WalletId == walletId && r.UserId == memberUserId && r.LiabilityId != null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, owner), ct);
        }

        // Their other recurring rules would keep recording into a wallet they're no longer in: they become personal too.
        var rules = await db.RecurringTransactions
            .Where(r => r.WalletId == walletId && r.UserId == memberUserId && r.LiabilityId == null)
            .Select(r => new { r.Id, r.CategoryId })
            .ToListAsync(ct);

        foreach (var rule in rules)
        {
            var personal = await MapCategoryAsync(db, rule.CategoryId, memberUserId, null, ct);
            await db.RecurringTransactions
                .Where(r => r.Id == rule.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.WalletId, (long?)null)
                    .SetProperty(r => r.CategoryId, personal), ct);

            // The wallet's account isn't theirs to pay from any more.
            await db.RecurringTransactions
                .Where(r => r.Id == rule.Id && r.Account != null && r.Account.WalletId == walletId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AccountId, (long?)null), ct);
        }
    }

    /// <summary>
    /// The transactions a user may edit or delete: their own, and other members'
    /// in wallets where the owner allowed members to edit each other's entries.
    /// </summary>
    public static IQueryable<Transaction> EditableTransactions(ExpensesDbContext db, long userId) =>
        db.Transactions.Where(t =>
            t.UserId == userId ||
            (t.WalletId != null && t.Wallet!.MembersEditAll && db.WalletMembers.Any(m => m.WalletId == t.WalletId && m.UserId == userId)));

    /// <summary>Whether the user may see and edit something of a book: their own personal one, or a wallet they belong to.</summary>
    public static Task<bool> CanUseAsync(ExpensesDbContext db, long userId, long? walletId, CancellationToken ct) =>
        walletId is { } wallet
            ? db.WalletMembers.AnyAsync(m => m.WalletId == wallet && m.UserId == userId, ct)
            : Task.FromResult(true);

    public static IQueryable<Account> VisibleAccounts(ExpensesDbContext db, long userId) =>
        db.Accounts.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    public static IQueryable<Budget> VisibleBudgets(ExpensesDbContext db, long userId) =>
        db.Budgets.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    public static IQueryable<Goal> VisibleGoals(ExpensesDbContext db, long userId) =>
        db.Goals.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    public static IQueryable<Reserve> VisibleReserves(ExpensesDbContext db, long userId) =>
        db.Reserves.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    public static IQueryable<RecurringTransaction> VisibleRecurring(ExpensesDbContext db, long userId) =>
        db.RecurringTransactions.Where(x =>
            (x.WalletId == null && x.UserId == userId) ||
            (x.WalletId != null && db.WalletMembers.Any(m => m.WalletId == x.WalletId && m.UserId == userId)));

    /// <summary>
    /// The entries a budget or goal of this book counts: every member's in a wallet,
    /// or for a personal one all of the user's own.
    /// </summary>
    public static IQueryable<Transaction> CountedBy(ExpensesDbContext db, long userId, long? walletId) =>
        walletId is { } wallet
            ? db.Transactions.Where(t => t.WalletId == wallet)
            : db.Transactions.Where(t => t.UserId == userId);

    /// <summary>
    /// One-time upgrade of wallets created before wallets had categories: seeds
    /// them from the owner's categories and moves their transactions onto the
    /// wallet's same-named ones. A wallet that has categories is left alone, so
    /// running it again does nothing.
    /// </summary>
    public static async Task<int> UpgradeWalletsAsync(ExpensesDbContext db, CancellationToken ct)
    {
        var wallets = await db.Wallets
            .Where(w => !db.Categories.Any(c => c.WalletId == w.Id))
            .Select(w => new { w.Id, OwnerId = w.Members.Where(m => m.Role == WalletRole.Owner).Select(m => (long?)m.UserId).FirstOrDefault() })
            .ToListAsync(ct);

        foreach (var wallet in wallets.Where(w => w.OwnerId is not null))
        {
            await SeedAsync(db, wallet.Id, wallet.OwnerId!.Value, ct);

            var used = await db.Transactions
                .Where(t => t.WalletId == wallet.Id && t.CategoryId != null)
                .Select(t => new { t.UserId, CategoryId = t.CategoryId!.Value })
                .Distinct()
                .ToListAsync(ct);

            foreach (var entry in used)
            {
                var shared = await MapCategoryAsync(db, entry.CategoryId, entry.UserId, wallet.Id, ct);
                await db.Transactions
                    .Where(t => t.WalletId == wallet.Id && t.UserId == entry.UserId && t.CategoryId == entry.CategoryId)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.CategoryId, shared), ct);
            }
        }

        return wallets.Count;
    }
}
