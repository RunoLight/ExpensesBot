using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker;

/// <summary>
/// Loads transactions converted into one currency at the rate of each one's
/// day, so reminders, reports and budget alerts count every currency, not only
/// the one they are written in.
/// </summary>
public static class ConvertedTotals
{
    public sealed record Entry(TransactionType Type, string? CategoryName, long AmountMinor);

    public static async Task<List<Entry>> LoadAsync(
        ExpensesDbContext db,
        IQueryable<Transaction> query,
        string currency,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var rows = await query
            .AsNoTracking()
            .Select(t => new
            {
                t.Type,
                CategoryName = t.Category != null ? t.Category.Name : null,
                t.AmountMinor,
                t.Currency,
                t.OccurredAtUtc
            })
            .ToListAsync(ct);

        var rates = await RateHistory.LoadForAsync(db, rows.Select(r => r.OccurredAtUtc), nowUtc, ct);

        return rows
            .Select(r => new Entry(r.Type, r.CategoryName, rates.ConvertOrZero(r.AmountMinor, r.Currency, currency, r.OccurredAtUtc)))
            .ToList();
    }

    /// <summary>The largest expense categories, as (name, total) pairs; null name means no category.</summary>
    public static List<(string? Name, long Total)> TopExpenseCategories(IEnumerable<Entry> entries, int count) =>
        entries
            .Where(e => e.Type == TransactionType.Expense)
            .GroupBy(e => e.CategoryName)
            .Select(g => (Name: g.Key, Total: g.Sum(e => e.AmountMinor)))
            .OrderByDescending(x => x.Total)
            .Take(count)
            .ToList();
}
