using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>Rates of one day (or the built-in fallback), with cross rates through AMD.</summary>
public sealed record ExchangeRateTable(
    IReadOnlyDictionary<(string From, string To), decimal> Rates,
    DateTime AsOfUtc,
    bool IsFallback)
{
    // Approximate value of one unit in AMD; used only when nothing is stored.
    private static readonly Dictionary<string, decimal> FallbackAmdPerUnit = new()
    {
        ["AMD"] = 1m,
        ["USD"] = 390m,
        ["RUB"] = 4.8m
    };

    public static ExchangeRateTable Fallback(DateTime asOfUtc)
    {
        var rates = new Dictionary<(string From, string To), decimal>();

        foreach (var from in Currencies.Supported)
        foreach (var to in Currencies.Supported)
        {
            if (from != to)
                rates[(from, to)] = FallbackAmdPerUnit[from] / FallbackAmdPerUnit[to];
        }

        return new ExchangeRateTable(rates, asOfUtc, IsFallback: true);
    }

    /// <summary>
    /// A table of stored rows. Any supported pair missing from them keeps its
    /// fallback value, and the table is then flagged as fallback.
    /// </summary>
    public static ExchangeRateTable FromRows(IReadOnlyCollection<ExchangeRate> rows, DateTime asOfUtc)
    {
        var fallback = Fallback(asOfUtc);
        if (rows.Count == 0)
            return fallback;

        var rates = new Dictionary<(string From, string To), decimal>(fallback.Rates);
        foreach (var row in rows)
            rates[(row.FromCurrency, row.ToCurrency)] = row.Rate;

        var hasAllPairs = fallback.Rates.Keys.All(pair =>
            rows.Any(x => x.FromCurrency == pair.From && x.ToCurrency == pair.To));

        return new ExchangeRateTable(rates, asOfUtc, IsFallback: !hasAllPairs);
    }

    public decimal? GetRate(string from, string to)
    {
        if (from == to)
            return 1m;

        if (Rates.TryGetValue((from, to), out var direct))
            return direct;

        if (Rates.TryGetValue((to, from), out var inverse) && inverse != 0)
            return 1m / inverse;

        // Cross rate through AMD.
        if (from != Currencies.Default && to != Currencies.Default &&
            GetRate(from, Currencies.Default) is { } toBase &&
            GetRate(Currencies.Default, to) is { } fromBase)
        {
            return toBase * fromBase;
        }

        return null;
    }

    /// <summary>Converts minor units; returns null when no rate is known.</summary>
    public long? Convert(long amountMinor, string from, string to)
    {
        var rate = GetRate(from, to);
        if (rate is null)
            return null;

        return (long)decimal.Round(amountMinor * rate.Value, 0, MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// Daily rates over a period. Income and expenses are converted at the rate of
/// the day they happened, so last year's spending doesn't change with today's
/// rate. A day without rates (weekend, holiday) uses the latest earlier day.
/// </summary>
public sealed class RateHistory
{
    /// <summary>A rate older than this for the requested day makes the result approximate.</summary>
    public static readonly int MaxGapDays = 14;

    private readonly SortedList<DateOnly, ExchangeRateTable> days;
    private readonly DateOnly today;

    private RateHistory(SortedList<DateOnly, ExchangeRateTable> days, DateOnly today)
    {
        this.days = days;
        this.today = today;
    }

    /// <summary>
    /// True once any conversion used built-in fallback rates or a rate more than
    /// <see cref="MaxGapDays"/> days away from the transaction's day.
    /// </summary>
    public bool UsedApproximateRates { get; private set; }

    public static RateHistory Empty(DateOnly today) => new([], today);

    /// <summary>Loads the days needed to convert transactions that happened at <paramref name="datesUtc"/>.</summary>
    public static Task<RateHistory> LoadForAsync(
        ExpensesDbContext db,
        IEnumerable<DateTime> datesUtc,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(nowUtc);
        var dates = datesUtc.Select(DateOnly.FromDateTime).ToList();

        return dates.Count == 0
            ? Task.FromResult(Empty(today))
            : LoadAsync(db, dates.Min(), dates.Max(), today, ct);
    }

    /// <summary>Loads every stored day from the latest one on or before <paramref name="from"/> up to <paramref name="to"/>.</summary>
    public static async Task<RateHistory> LoadAsync(
        ExpensesDbContext db,
        DateOnly from,
        DateOnly to,
        DateOnly today,
        CancellationToken ct)
    {
        if (to > today)
            to = today;

        var start = await db.ExchangeRates
            .Where(x => x.Date <= from)
            .MaxAsync(x => (DateOnly?)x.Date, ct) ?? from;

        var rows = await db.ExchangeRates
            .AsNoTracking()
            .Where(x => x.Date >= start && x.Date <= to)
            .ToListAsync(ct);

        // Nothing on or before the end of the period: the nearest later day is the best guess.
        if (rows.Count == 0)
        {
            var next = await db.ExchangeRates
                .Where(x => x.Date > to)
                .MinAsync(x => (DateOnly?)x.Date, ct);

            if (next is { } nextDate)
                rows = await db.ExchangeRates.AsNoTracking().Where(x => x.Date == nextDate).ToListAsync(ct);
        }

        return FromRows(rows, today);
    }

    public static RateHistory FromRows(IEnumerable<ExchangeRate> rows, DateOnly today)
    {
        var days = new SortedList<DateOnly, ExchangeRateTable>();

        foreach (var day in rows.GroupBy(x => x.Date))
        {
            var dayRows = day.ToList();
            days[day.Key] = ExchangeRateTable.FromRows(dayRows, dayRows.Max(x => x.FetchedAtUtc));
        }

        return new RateHistory(days, today);
    }

    /// <summary>The rates that apply to <paramref name="atUtc"/>.</summary>
    public ExchangeRateTable At(DateTime atUtc)
    {
        var day = DateOnly.FromDateTime(atUtc);
        if (day > today)
            day = today;

        if (days.Count == 0)
        {
            UsedApproximateRates = true;
            return ExchangeRateTable.Fallback(atUtc);
        }

        // Latest day on or before the requested one (binary search over the sorted keys).
        var keys = days.Keys;
        int lo = 0, hi = keys.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (keys[mid] <= day)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        var index = found >= 0 ? found : 0;
        var table = days.Values[index];

        if (found < 0 || day.DayNumber - keys[index].DayNumber > MaxGapDays || table.IsFallback)
            UsedApproximateRates = true;

        return table;
    }

    /// <summary>Converts minor units at the rate of the transaction's day.</summary>
    public long? Convert(long amountMinor, string from, string to, DateTime atUtc) =>
        from == to ? amountMinor : At(atUtc).Convert(amountMinor, from, to);

    /// <summary>Like <see cref="Convert"/>, counting an unknown pair as zero.</summary>
    public long ConvertOrZero(long amountMinor, string from, string to, DateTime atUtc) =>
        Convert(amountMinor, from, to, atUtc) ?? 0;
}
