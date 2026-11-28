using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>Income and expenses of one calendar month, in one currency.</summary>
public sealed record MonthFlow(DateOnly Month, long IncomeMinor, long ExpenseMinor)
{
    public long SavedMinor => IncomeMinor - ExpenseMinor;

    /// <summary>The share of income kept, in percent; null without income.</summary>
    public double? SavingsRate => IncomeMinor > 0 ? Math.Round(100.0 * SavedMinor / IncomeMinor, 1) : null;
}

/// <summary>Expenses of one category over a period.</summary>
public sealed record CategoryTotal(long? CategoryId, string? Name, string? Icon, long AmountMinor);

/// <summary>
/// The numbers reports are made of — what came in and went out month by month, by category,
/// and what the plan expects in the months ahead — for one book, in one currency. Used by
/// the monthly message in the bot and by the Reports tab of the app.
/// </summary>
public static class MoneyReports
{
    /// <summary>
    /// The entries a book counts: a wallet's (every member's), or the user's personal ones — not
    /// what they recorded in wallets, since the personal plan and capital don't include those either.
    /// </summary>
    public static IQueryable<Transaction> Book(ExpensesDbContext db, long userId, long? walletId) =>
        Capture.InBook(db, userId, walletId);

    /// <summary>
    /// Month by month from <paramref name="fromMonth"/> for <paramref name="months"/> months (a month
    /// without entries is there with zeros), and the expenses of the whole period by category.
    /// Each entry counts at the rate of its own day.
    /// </summary>
    public static async Task<(List<MonthFlow> Months, List<CategoryTotal> Categories)> FlowsAsync(
        ExpensesDbContext db,
        IQueryable<Transaction> book,
        string currency,
        DateOnly fromMonth,
        int months,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var from = fromMonth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var to = fromMonth.AddMonths(months).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var rows = await book
            .AsNoTracking()
            .Where(t => t.OccurredAtUtc >= from && t.OccurredAtUtc < to)
            .Select(t => new
            {
                t.Type,
                t.AmountMinor,
                t.Currency,
                t.OccurredAtUtc,
                t.CategoryId,
                CategoryName = t.Category != null ? t.Category.Name : null,
                CategoryIcon = t.Category != null ? t.Category.Icon : null
            })
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, rows.Select(r => r.OccurredAtUtc), nowUtc, ct);
        var converted = rows.Select(r => new
        {
            r.Type,
            Amount = rates.ConvertOrZero(r.AmountMinor, r.Currency, currency, r.OccurredAtUtc),
            Month = new DateOnly(r.OccurredAtUtc.Year, r.OccurredAtUtc.Month, 1),
            r.CategoryId,
            r.CategoryName,
            r.CategoryIcon
        }).ToList();

        var flows = Enumerable.Range(0, months)
            .Select(i => fromMonth.AddMonths(i))
            .Select(month => new MonthFlow(
                month,
                converted.Where(r => r.Month == month && r.Type == TransactionType.Income).Sum(r => r.Amount),
                converted.Where(r => r.Month == month && r.Type == TransactionType.Expense).Sum(r => r.Amount)))
            .ToList();

        var categories = converted
            .Where(r => r.Type == TransactionType.Expense)
            .GroupBy(r => r.CategoryName is null ? (long?)null : r.CategoryId)
            .Select(g => new CategoryTotal(g.Key, g.First().CategoryName, g.First().CategoryIcon, g.Sum(r => r.Amount)))
            .OrderByDescending(c => c.AmountMinor)
            .ToList();

        return (flows, categories);
    }

    /// <summary>One month of the plan: regular income and payments due in it, and what reserves ask to set aside.</summary>
    public sealed record PlannedMonth(DateOnly Month, long IncomeMinor, long PaymentsMinor, long ReservesMinor);

    /// <summary>
    /// What the active regular payments of a book will record month by month from
    /// <paramref name="fromMonth"/> (from today on in the current month), and the set-asides
    /// its reserves ask for, at today's rates.
    /// </summary>
    public static async Task<List<PlannedMonth>> PlannedAsync(
        ExpensesDbContext db,
        long userId,
        long? walletId,
        string currency,
        DateOnly fromMonth,
        int months,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var rules = await db.RecurringTransactions.AsNoTracking()
            .Where(r => r.IsActive && (walletId == null ? r.WalletId == null && r.UserId == userId : r.WalletId == walletId))
            .ToListAsync(ct);

        var reserves = await db.Reserves.AsNoTracking()
            .Where(r => walletId == null ? r.WalletId == null && r.UserId == userId : r.WalletId == walletId)
            .ToListAsync(ct);

        var rates = (await RateHistory.LoadForAsync(db, [nowUtc], nowUtc, ct)).At(nowUtc);
        long Convert(long minor, string from) => rates.Convert(minor, from, currency) ?? 0;

        var today = DateOnly.FromDateTime(nowUtc);
        var result = new List<PlannedMonth>();

        for (var i = 0; i < months; i++)
        {
            var month = fromMonth.AddMonths(i);
            var start = month < today ? today : month;
            var end = month.AddMonths(1).AddDays(-1);
            if (end < start)
            {
                result.Add(new PlannedMonth(month, 0, 0, 0));
                continue;
            }

            long income = 0, payments = 0;
            foreach (var rule in rules)
            {
                var count = PaymentSchedule.Dates(rule, start, end).Count();
                if (count == 0)
                    continue;

                var amount = Convert(rule.AmountMinor, rule.Currency) * count;
                if (rule.Type == TransactionType.Income)
                    income += amount;
                else
                    payments += amount;
            }

            // A reserve asks for its share every month until its due date; in the month it is paid the
            // payment itself comes out of what was set aside, so only the set-aside is counted.
            var reserveShare = reserves.Sum(r =>
            {
                var plan = ReservePlan.For(r.AmountMinor, r.SavedMinor, r.IntervalMonths, r.NextDueDate, month);
                var share = i == 0 ? plan.MonthlyNow : plan.MonthlyEven;
                return Convert(share, r.Currency);
            });

            result.Add(new PlannedMonth(month, income, payments, reserveShare));
        }

        return result;
    }
}
