using ExpensesBot.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Services;

/// <summary>
/// Reads the daily rates written by the Worker (Central Bank of Russia feed).
/// <see cref="GetAsync"/> gives today's rates for the rates and convert
/// endpoints; <see cref="GetHistoryAsync"/> gives the rates of each day a set
/// of transactions happened on. Without stored rates both fall back to
/// approximate built-in values and say so.
/// </summary>
public sealed class ExchangeRateProvider(ExpensesDbContext db, TimeProvider clock)
{
    // CBR does not publish on weekends/holidays, so allow a few days.
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(4);

    /// <summary>The latest stored day, or the fallback when it is older than <see cref="MaxAge"/>.</summary>
    public async Task<ExchangeRateTable> GetAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;

        var latestDay = await db.ExchangeRates.MaxAsync(x => (DateOnly?)x.Date, ct);
        if (latestDay is null)
            return ExchangeRateTable.Fallback(now);

        var rows = await db.ExchangeRates
            .AsNoTracking()
            .Where(x => x.Date == latestDay.Value)
            .ToListAsync(ct);

        var fetchedAt = rows.Max(x => x.FetchedAtUtc);
        return now - fetchedAt > MaxAge
            ? ExchangeRateTable.Fallback(now)
            : ExchangeRateTable.FromRows(rows, fetchedAt);
    }

    /// <summary>Rates for converting transactions that happened at <paramref name="datesUtc"/>.</summary>
    public Task<RateHistory> GetHistoryAsync(IEnumerable<DateTime> datesUtc, CancellationToken ct = default) =>
        RateHistory.LoadForAsync(db, datesUtc, clock.GetUtcNow().UtcDateTime, ct);
}
