using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>Balances of accounts: the opening balance, plus entries recorded to the account, plus transfers.</summary>
public static class AccountBalances
{
    /// <summary>Current balances in each account's own currency. Entries in other currencies count at the rate of their day.</summary>
    public static async Task<Dictionary<long, long>> ComputeAsync(
        ExpensesDbContext db, IReadOnlyCollection<Account> accounts, DateTime nowUtc, CancellationToken ct)
    {
        var ids = accounts.Select(a => a.Id).ToList();

        var entries = await db.Transactions
            .AsNoTracking()
            .Where(t => t.AccountId != null && ids.Contains(t.AccountId.Value))
            .Select(t => new { AccountId = t.AccountId!.Value, t.Type, t.AmountMinor, t.Currency, t.OccurredAtUtc })
            .ToListAsync(ct);

        var transfers = await db.Transfers
            .AsNoTracking()
            .Where(t => (t.FromAccountId != null && ids.Contains(t.FromAccountId.Value)) ||
                        (t.ToAccountId != null && ids.Contains(t.ToAccountId.Value)))
            .Select(t => new { t.FromAccountId, t.ToAccountId, t.FromAmountMinor, t.ToAmountMinor })
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, entries.Select(e => e.OccurredAtUtc), nowUtc, ct);

        return accounts.ToDictionary(a => a.Id, a =>
            a.OpeningBalanceMinor +
            entries.Where(e => e.AccountId == a.Id).Sum(e =>
            {
                var amount = rates.ConvertOrZero(e.AmountMinor, e.Currency, a.Currency, e.OccurredAtUtc);
                return e.Type == TransactionType.Income ? amount : -amount;
            }) -
            transfers.Where(t => t.FromAccountId == a.Id).Sum(t => t.FromAmountMinor) +
            transfers.Where(t => t.ToAccountId == a.Id).Sum(t => t.ToAmountMinor));
    }
}

/// <summary>
/// Everything one book owns and owes: its accounts, assets and debts, with today's values.
/// A personal book is the user's own (not their wallets'); a wallet's is shared by its members.
/// </summary>
public sealed class CapitalBook
{
    public required string BookKey { get; init; }
    public required IReadOnlyList<(Account Account, long Balance)> Accounts { get; init; }

    /// <summary>Assets that aren't archived, with their latest valuation (0 without one) and the one before it.</summary>
    public required IReadOnlyList<(Asset Asset, AssetValuation? Latest, AssetValuation? Previous)> Assets { get; init; }

    /// <summary>Debts that aren't closed.</summary>
    public required IReadOnlyList<Liability> Liabilities { get; init; }

    /// <summary>Today's rates (the latest stored day).</summary>
    public required ExchangeRateTable Rates { get; init; }

    public long AccountsIn(string currency) =>
        Accounts.Where(a => !a.Account.IsArchived).Sum(a => Rates.Convert(a.Balance, a.Account.Currency, currency) ?? 0);

    public long AssetsIn(string currency) =>
        Assets.Sum(a => Rates.Convert(a.Latest?.ValueMinor ?? 0, a.Asset.Currency, currency) ?? 0);

    public long LiabilitiesIn(string currency) =>
        Liabilities.Sum(l => Rates.Convert(l.BalanceMinor, l.Currency, currency) ?? 0);

    public long NetWorthIn(string currency) => AccountsIn(currency) + AssetsIn(currency) - LiabilitiesIn(currency);

    public bool IsEmpty => Accounts.Count == 0 && Assets.Count == 0 && Liabilities.Count == 0;

    public static async Task<CapitalBook> LoadAsync(ExpensesDbContext db, long userId, long? walletId, DateTime nowUtc, CancellationToken ct)
    {
        var accounts = await InBook(db.Accounts, userId, walletId).AsNoTracking().ToListAsync(ct);
        var balances = await AccountBalances.ComputeAsync(db, accounts, nowUtc, ct);

        var assets = await InBook(db.Assets, userId, walletId)
            .AsNoTracking()
            .Where(a => !a.IsArchived)
            .Include(a => a.Valuations)
            .ToListAsync(ct);

        var liabilities = await InBook(db.Liabilities, userId, walletId)
            .AsNoTracking()
            .Where(l => !l.IsClosed)
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, [nowUtc], nowUtc, ct);

        return new CapitalBook
        {
            BookKey = NetWorthSnapshot.KeyFor(userId, walletId),
            Accounts = accounts.Select(a => (a, balances[a.Id])).ToList(),
            Assets = assets.Select(a =>
            {
                var latest = a.Valuations.OrderByDescending(v => v.Date).Take(2).ToList();
                return (a, latest.ElementAtOrDefault(0), latest.ElementAtOrDefault(1));
            }).ToList(),
            Liabilities = liabilities,
            Rates = rates.At(nowUtc)
        };
    }

    private static IQueryable<Account> InBook(IQueryable<Account> q, long userId, long? walletId) =>
        walletId is { } w ? q.Where(x => x.WalletId == w) : q.Where(x => x.WalletId == null && x.UserId == userId);

    private static IQueryable<Asset> InBook(IQueryable<Asset> q, long userId, long? walletId) =>
        walletId is { } w ? q.Where(x => x.WalletId == w) : q.Where(x => x.WalletId == null && x.UserId == userId);

    private static IQueryable<Liability> InBook(IQueryable<Liability> q, long userId, long? walletId) =>
        walletId is { } w ? q.Where(x => x.WalletId == w) : q.Where(x => x.WalletId == null && x.UserId == userId);

    /// <summary>
    /// Writes this month's snapshot of the book (the month's last state wins), in
    /// <see cref="Currencies.Default"/>. An empty book with no history isn't recorded.
    /// The caller saves.
    /// </summary>
    public async Task SnapshotAsync(ExpensesDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        var month = new DateOnly(nowUtc.Year, nowUtc.Month, 1);
        var snapshot = await db.NetWorthSnapshots.FirstOrDefaultAsync(s => s.BookKey == BookKey && s.Month == month, ct);

        if (snapshot is null)
        {
            if (IsEmpty && !await db.NetWorthSnapshots.AnyAsync(s => s.BookKey == BookKey, ct))
                return;

            snapshot = new NetWorthSnapshot { BookKey = BookKey, Month = month };
            db.NetWorthSnapshots.Add(snapshot);
        }

        snapshot.AccountsMinor = AccountsIn(Currencies.Default);
        snapshot.AssetsMinor = AssetsIn(Currencies.Default);
        snapshot.LiabilitiesMinor = LiabilitiesIn(Currencies.Default);
        snapshot.UpdatedAtUtc = nowUtc;
    }
}

/// <summary>What the regular payments and early repayments of a debt do to its balance.</summary>
public static class LiabilityPayments
{
    /// <summary>
    /// A regular payment: the month's interest on what is owed is paid first, the rest lowers
    /// the balance. The last payment closes the debt. The caller saves.
    /// </summary>
    public static async Task ApplyScheduledAsync(
        ExpensesDbContext db, long liabilityId, long paymentMinor, string paymentCurrency, DateOnly date, DateTime nowUtc, CancellationToken ct)
    {
        var liability = await db.Liabilities.FirstOrDefaultAsync(l => l.Id == liabilityId, ct);
        if (liability is null || liability.IsClosed)
            return;

        var payment = paymentCurrency == liability.Currency
            ? paymentMinor
            : (await RateHistory.LoadForAsync(db, [nowUtc], nowUtc, ct)).ConvertOrZero(paymentMinor, paymentCurrency, liability.Currency, nowUtc);

        var interest = LoanMath.Interest(liability.BalanceMinor, liability.AnnualRate);
        liability.BalanceMinor = Math.Max(0, liability.BalanceMinor - Math.Max(0, payment - interest));
        liability.BalanceDate = date;

        if (liability.BalanceMinor == 0)
            liability.IsClosed = true;
    }
}
