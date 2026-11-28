using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Reports;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Reports of a book: month-by-month income and expenses with the share kept, the net worth's
/// history and structure, budgets against spending, and a 12-month forecast of the balance.
/// The forecast is the plan (regular income and payments on their days, reserve set-asides)
/// plus the usual income and spending outside the plan, averaged over the complete months.
/// </summary>
public sealed class ReportService(ExpensesDbContext db, CapitalService capital, BudgetService budgets, TimeProvider clock)
{
    public const int DefaultMonths = 12;
    public const int MaxMonths = 36;
    public const int ForecastMonths = 12;

    public async Task<Result<ReportsResponse>> GetAsync(long userId, long? walletId, string? currency, int months, CancellationToken ct)
    {
        if (!await WalletBooks.CanUseAsync(db, userId, walletId, ct))
            return Error.NotFound();

        months = Math.Clamp(months <= 0 ? DefaultMonths : months, 2, MaxMonths);
        var now = clock.GetUtcNow().UtcDateTime;
        var target = Currencies.TryNormalize(currency, out var requested)
            ? requested
            : await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayCurrency).FirstAsync(ct);

        var thisMonth = new DateOnly(now.Year, now.Month, 1);
        var from = thisMonth.AddMonths(-(months - 1));
        var book = MoneyReports.Book(db, userId, walletId);

        var (flows, _) = await MoneyReports.FlowsAsync(db, book, target, from, months, now, ct);

        // Averages are over the complete months since the first one with any entry,
        // so a book started in September isn't averaged with empty months before it.
        var complete = flows.Take(flows.Count - 1)
            .SkipWhile(f => f.IncomeMinor == 0 && f.ExpenseMinor == 0)
            .ToList();

        var averageIncome = complete.Count > 0 ? (long)complete.Average(f => f.IncomeMinor) : 0;
        var averageExpense = complete.Count > 0 ? (long)complete.Average(f => f.ExpenseMinor) : 0;
        var totalIncome = complete.Sum(f => f.IncomeMinor);
        double? savingsRate = totalIncome > 0 ? Math.Round(100.0 * (totalIncome - complete.Sum(f => f.ExpenseMinor)) / totalIncome, 1) : null;

        var categories = complete.Count == 0
            ? []
            : (await MoneyReports.FlowsAsync(db, book, target, complete[0].Month, complete.Count, now, ct)).Categories;
        var categoryTotal = Math.Max(1, categories.Sum(c => c.AmountMinor));

        // The usual income and spending outside the plan: the regular payments are counted from the plan instead.
        List<MonthFlow> unplanned = [];
        if (complete.Count > 0)
            (unplanned, _) = await MoneyReports.FlowsAsync(db, book.Where(t => t.RecurringTransactionId == null && t.Source != TransactionSource.Recurring), target,
                complete[0].Month, complete.Count, now, ct);
        var usualIncome = unplanned.Count > 0 ? (long)unplanned.Average(f => f.IncomeMinor) : 0;
        var usualExpense = unplanned.Count > 0 ? (long)unplanned.Average(f => f.ExpenseMinor) : 0;

        var capitalBook = await CapitalBook.LoadAsync(db, userId, walletId, now, ct);
        var history = await capital.HistoryAsync(capitalBook.BookKey, target, now, ct);
        var structure = Structure(capitalBook, target);

        var budgetRows = (await budgets.GetActiveAsync(userId, ct))
            .Where(b => b.WalletId == walletId && b.StartDateUtc <= now && b.EndDateUtc >= now)
            .Select(b => new BudgetVsActual(b.Id, b.CategoryName, b.CategoryIcon, b.AmountMinor, b.SpentAmountMinor,
                b.AmountMinor > 0 ? Math.Round(100.0 * b.SpentAmountMinor / b.AmountMinor, 1) : 0, b.Period))
            .OrderByDescending(b => b.Percent)
            .ToList();

        var forecast = await ForecastAsync(userId, walletId, target, capitalBook, usualIncome, usualExpense, now, ct);
        var liquid = capitalBook.AccountsIn(target);

        return new ReportsResponse(
            target,
            flows.Select(f => new MonthFlowItem(f.Month, f.IncomeMinor, f.ExpenseMinor, f.SavedMinor, f.SavingsRate)).ToList(),
            averageIncome,
            averageExpense,
            savingsRate,
            categories.Take(10).Select(c => new CategoryShare(c.CategoryId, c.Name, c.Icon, c.AmountMinor,
                Math.Round(100.0 * c.AmountMinor / categoryTotal, 1))).ToList(),
            history,
            structure,
            budgetRows,
            forecast,
            averageExpense > 0 && liquid > 0 ? Math.Round((double)liquid / averageExpense, 1) : null,
            capitalBook.Rates.IsFallback);
    }

    /// <summary>
    /// Month by month: the plan (regular income and payments on their days, from today on) plus the
    /// usual income and spending outside it; the balance starts with the money in accounts. The free
    /// balance also leaves out what reserves hold and ask to set aside.
    /// </summary>
    private async Task<List<ForecastMonth>> ForecastAsync(
        long userId, long? walletId, string currency, CapitalBook book, long usualIncome, long usualExpense, DateTime now, CancellationToken ct)
    {
        var thisMonth = new DateOnly(now.Year, now.Month, 1);
        var planned = await MoneyReports.PlannedAsync(db, userId, walletId, currency, thisMonth, ForecastMonths, now, ct);

        var reserves = await db.Reserves.AsNoTracking()
            .Where(r => walletId == null ? r.WalletId == null && r.UserId == userId : r.WalletId == walletId)
            .Select(r => new { r.SavedMinor, r.Currency })
            .ToListAsync(ct);
        var held = reserves.Sum(r => book.Rates.Convert(r.SavedMinor, r.Currency, currency) ?? 0);

        // What is left of the current month counts in proportion.
        var daysInMonth = DateTime.DaysInMonth(now.Year, now.Month);
        var leftThisMonth = (daysInMonth - now.Day + 1) / (double)daysInMonth;

        var balance = book.AccountsIn(currency);
        var setAside = held;
        var result = new List<ForecastMonth>();

        foreach (var month in planned)
        {
            var share = month.Month == thisMonth ? leftThisMonth : 1.0;
            var income = month.IncomeMinor + (long)(usualIncome * share);
            var expense = month.PaymentsMinor + (long)(usualExpense * share);

            balance += income - expense;
            setAside += month.ReservesMinor;
            result.Add(new ForecastMonth(month.Month, income, expense, month.ReservesMinor, balance, balance - setAside));
        }

        return result;
    }

    private static CapitalStructure Structure(CapitalBook book, string currency)
    {
        var parts = new List<(string Kind, string Currency, long Amount)>();
        parts.AddRange(book.Accounts.Where(a => !a.Account.IsArchived)
            .Select(a => (a.Account.Kind.ToString().ToLowerInvariant(), a.Account.Currency, book.Rates.Convert(a.Balance, a.Account.Currency, currency) ?? 0)));
        parts.AddRange(book.Assets
            .Select(a => (a.Asset.Kind.ToString().ToLowerInvariant(), a.Asset.Currency, book.Rates.Convert(a.Latest?.ValueMinor ?? 0, a.Asset.Currency, currency) ?? 0)));

        var gross = Math.Max(1, parts.Where(p => p.Amount > 0).Sum(p => p.Amount));

        var byKind = parts.GroupBy(p => p.Kind)
            .Select(g => new StructurePart(g.Key, g.Sum(p => p.Amount), Math.Round(100.0 * g.Sum(p => p.Amount) / gross, 1)))
            .Where(p => p.AmountMinor != 0)
            .OrderByDescending(p => p.AmountMinor)
            .ToList();

        var debts = book.LiabilitiesIn(currency);
        if (debts > 0)
            byKind.Add(new StructurePart("debt", -debts, Math.Round(-100.0 * debts / gross, 1)));

        var byCurrency = parts.GroupBy(p => p.Currency)
            .Select(g => new StructurePart(g.Key, g.Sum(p => p.Amount), Math.Round(100.0 * g.Sum(p => p.Amount) / gross, 1)))
            .Where(p => p.AmountMinor != 0)
            .OrderByDescending(p => p.AmountMinor)
            .ToList();

        return new CapitalStructure(byKind, byCurrency);
    }
}
