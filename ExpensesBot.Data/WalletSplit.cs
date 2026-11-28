using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Who owes whom in a wallet whose spending is split. Each member's part of the spending since
/// <see cref="Wallet.SplitSince"/> is their share weight over everyone's; what they paid (the
/// expenses they recorded) minus that part, plus what they paid others back, is their balance —
/// positive: the others owe them. Income isn't split: a salary paid into the family pot isn't
/// something to pay back. Amounts are counted in one currency, each at its day's rate.
/// </summary>
public static class WalletSplit
{
    public sealed record Member(long UserId, string Name, int Weight, long PaidMinor, long ShareMinor, long SettledMinor)
    {
        /// <summary>Positive: the others owe this member; negative: this member owes.</summary>
        public long BalanceMinor => PaidMinor - ShareMinor + SettledMinor;
    }

    /// <summary>One payment that, with the others, evens everybody out.</summary>
    public sealed record Payment(long FromUserId, long ToUserId, long AmountMinor);

    public sealed record Result(
        bool Enabled,
        DateOnly? Since,
        string Currency,
        long TotalMinor,
        IReadOnlyList<Member> Members,
        IReadOnlyList<Payment> ToSettle,
        bool UsedApproximateRates);

    public static async Task<Result?> ComputeAsync(ExpensesDbContext db, long walletId, string currency, DateTime nowUtc, CancellationToken ct)
    {
        var wallet = await db.Wallets.AsNoTracking()
            .Where(w => w.Id == walletId)
            .Select(w => new
            {
                w.SplitEnabled,
                w.SplitSince,
                Members = w.Members.OrderBy(m => m.JoinedAtUtc)
                    .Select(m => new { m.UserId, Name = m.User.DisplayName ?? "", m.ShareWeight }).ToList()
            })
            .FirstOrDefaultAsync(ct);
        if (wallet is null)
            return null;

        var since = (wallet.SplitSince ?? DateOnly.FromDateTime(nowUtc)).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var ids = wallet.Members.Select(m => m.UserId).ToList();

        var expenses = await db.Transactions.AsNoTracking()
            .Where(t => t.WalletId == walletId && t.Type == TransactionType.Expense && t.OccurredAtUtc >= since && ids.Contains(t.UserId))
            .Select(t => new { t.UserId, t.AmountMinor, t.Currency, t.OccurredAtUtc })
            .ToListAsync(ct);

        var settlements = await db.WalletSettlements.AsNoTracking()
            .Where(s => s.WalletId == walletId && s.OccurredAtUtc >= since && ids.Contains(s.FromUserId) && ids.Contains(s.ToUserId))
            .Select(s => new { s.FromUserId, s.ToUserId, s.AmountMinor, s.Currency, s.OccurredAtUtc })
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db,
            expenses.Select(e => e.OccurredAtUtc).Concat(settlements.Select(s => s.OccurredAtUtc)), nowUtc, ct);

        var paid = ids.ToDictionary(id => id, _ => 0L);
        foreach (var e in expenses)
            paid[e.UserId] += rates.ConvertOrZero(e.AmountMinor, e.Currency, currency, e.OccurredAtUtc);

        var settled = ids.ToDictionary(id => id, _ => 0L);
        foreach (var s in settlements)
        {
            var amount = rates.ConvertOrZero(s.AmountMinor, s.Currency, currency, s.OccurredAtUtc);
            settled[s.FromUserId] += amount;
            settled[s.ToUserId] -= amount;
        }

        var total = paid.Values.Sum();
        var shares = Shares(total, wallet.Members.Select(m => Math.Max(0, m.ShareWeight)).ToList());
        var members = wallet.Members
            .Select((m, i) => new Member(m.UserId, m.Name, m.ShareWeight, paid[m.UserId], shares[i], settled[m.UserId]))
            .ToList();

        return new Result(wallet.SplitEnabled, wallet.SplitSince, currency, total, members,
            wallet.SplitEnabled ? Simplify(members) : [], rates.UsedApproximateRates);
    }

    /// <summary>
    /// The total cut by weights, to the minor unit: the remainders go one by one to the largest
    /// fractions, so the parts always add up to the total exactly.
    /// </summary>
    public static long[] Shares(long total, IReadOnlyList<int> weights)
    {
        var sum = weights.Sum(w => (long)w);
        if (sum == 0 || weights.Count == 0)
            return new long[weights.Count];

        var exact = weights.Select(w => (decimal)total * w / sum).ToList();
        var shares = exact.Select(x => (long)Math.Floor(x)).ToArray();
        var left = total - shares.Sum();
        foreach (var i in Enumerable.Range(0, weights.Count).OrderByDescending(i => exact[i] - shares[i]).ThenBy(i => i).Take((int)left))
            shares[i]++;

        return shares;
    }

    /// <summary>
    /// The fewest payments that settle everyone: the one who owes most pays the one owed most,
    /// as much as either side allows, until all balances are zero (at most members − 1 payments).
    /// </summary>
    public static List<Payment> Simplify(IReadOnlyList<Member> members)
    {
        var owe = members.Where(m => m.BalanceMinor < 0).Select(m => (m.UserId, Left: -m.BalanceMinor)).OrderByDescending(x => x.Left).ToList();
        var owed = members.Where(m => m.BalanceMinor > 0).Select(m => (m.UserId, Left: m.BalanceMinor)).OrderByDescending(x => x.Left).ToList();

        var payments = new List<Payment>();
        int i = 0, j = 0;
        while (i < owe.Count && j < owed.Count)
        {
            var amount = Math.Min(owe[i].Left, owed[j].Left);
            if (amount > 0)
                payments.Add(new Payment(owe[i].UserId, owed[j].UserId, amount));

            owe[i] = owe[i] with { Left = owe[i].Left - amount };
            owed[j] = owed[j] with { Left = owed[j].Left - amount };
            if (owe[i].Left == 0) i++;
            if (owed[j].Left == 0) j++;
        }

        return payments;
    }
}
