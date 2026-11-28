using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Turning a bank's message or a statement row into an entry: which account it belongs to,
/// which category it probably is (the one this merchant had last time), and whether it is
/// already recorded (the same amount, currency and direction around the same time).
/// </summary>
public static class Capture
{
    /// <summary>How far apart an entry and a bank's message about it can be and still be the same operation.</summary>
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromHours(36);

    /// <summary>The user's (or the wallet's) active account with this card's last digits.</summary>
    public static Task<Account?> AccountForCardAsync(ExpensesDbContext db, long userId, string? cardSuffix, CancellationToken ct) =>
        cardSuffix is null
            ? Task.FromResult<Account?>(null)
            : WalletBooks.VisibleAccounts(db, userId).AsNoTracking()
                .Where(a => !a.IsArchived && a.CardSuffix == cardSuffix)
                .OrderBy(a => a.WalletId == null ? 0 : 1)
                .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The category the book gave this merchant (or note) most recently: entries from
    /// "PYATEROCHKA" were groceries before, so they are groceries now.
    /// </summary>
    public static async Task<long?> RememberedCategoryAsync(
        ExpensesDbContext db, long userId, long? walletId, string? merchant, TransactionType type, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(merchant))
            return null;

        // Folded in .NET on both sides: SQLite's lower() leaves Cyrillic and Armenian as they are.
        var key = merchant.Trim().ToLowerInvariant();
        return await InBook(db, userId, walletId)
            .AsNoTracking()
            .Where(t => t.Type == type && t.CategoryId != null && t.Note != null && ExpensesDbContext.Fold(t.Note) == key &&
                        !t.Category!.IsArchived)
            .OrderByDescending(t => t.OccurredAtUtc)
            .Select(t => t.CategoryId)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>An entry of the book that is probably this same operation, or null.</summary>
    public static Task<Transaction?> FindDuplicateAsync(
        ExpensesDbContext db, long userId, long? walletId, long amountMinor, string currency, TransactionType type,
        DateTime occurredAtUtc, CancellationToken ct)
    {
        var from = occurredAtUtc - DuplicateWindow;
        var to = occurredAtUtc + DuplicateWindow;
        return InBook(db, userId, walletId)
            .AsNoTracking()
            .Where(t => t.AmountMinor == amountMinor && t.Currency == currency && t.Type == type &&
                        t.OccurredAtUtc >= from && t.OccurredAtUtc <= to)
            .OrderBy(t => t.OccurredAtUtc)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The entries of exactly one book: a wallet's, or the user's personal ones — not their wallet entries,
    /// whose categories belong to another book.
    /// </summary>
    public static IQueryable<Transaction> InBook(ExpensesDbContext db, long userId, long? walletId) =>
        walletId is { } wallet
            ? WalletBooks.CountedBy(db, userId, wallet)
            : db.Transactions.Where(t => t.UserId == userId && t.WalletId == null);

    /// <summary>
    /// When a message names a moment: the bank writes local time, which is close enough to UTC
    /// for a day's entry (Armenia +4, Moscow +3); a date in the future or more than a month ago
    /// is a misreading, and the message counts as just now.
    /// </summary>
    public static DateTime OccurredAt(BankMessage message, DateTime nowUtc) =>
        message.OccurredAt is { } at && at <= nowUtc.AddHours(14) && at >= nowUtc.AddDays(-31)
            ? DateTime.SpecifyKind(at, DateTimeKind.Utc)
            : nowUtc;

    /// <summary>
    /// Records the difference between what the bank said at <paramref name="asOfUtc"/> and the account's
    /// balance at that moment as a correction dated then; null when they agree. Entries recorded after the
    /// message don't count, so an old message doesn't undo them.
    /// </summary>
    public static async Task<Transfer?> ReconcileAsync(
        ExpensesDbContext db, Account account, long bankBalanceMinor, long userId, string note, DateTime asOfUtc, DateTime nowUtc,
        CancellationToken ct)
    {
        var balance = await AccountBalances.AtAsync(db, account, asOfUtc, nowUtc, ct);
        var difference = bankBalanceMinor - balance;
        if (difference == 0)
            return null;

        var correction = new Transfer
        {
            UserId = userId,
            FromAccountId = difference < 0 ? account.Id : null,
            ToAccountId = difference > 0 ? account.Id : null,
            FromAmountMinor = Math.Abs(difference),
            ToAmountMinor = Math.Abs(difference),
            Note = note,
            OccurredAtUtc = asOfUtc,
            CreatedAtUtc = nowUtc
        };
        db.Transfers.Add(correction);
        return correction;
    }
}
