using System.Globalization;
using System.Net;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExpensesBot.Worker;

/// <summary>
/// Downloads daily rates from the Central Bank of Russia (cbr-xml-daily.ru)
/// and keeps a rate for every pair of supported currencies for every day, so
/// a transaction can be converted at the rate of the day it happened.
///
/// The feed is RUB-based: for each currency it gives how many roubles
/// <c>Nominal</c> units cost (e.g. AMD: Nominal 100, Value 24.3 means
/// 100 AMD = 24.3 RUB). Every cross rate is derived from those values:
/// rate(from → to) = rubPerUnit[from] / rubPerUnit[to].
///
/// Besides the latest rates, each run fills in missing past days from the
/// feed's archive: the days transactions happened on that have no rate from
/// the same or the previous <see cref="BackfillWindowDays"/> days.
/// </summary>
public sealed class ExchangeRateService(
    ILogger<ExchangeRateService> logger,
    IHttpClientFactory httpClientFactory,
    IServiceProvider serviceProvider,
    TimeProvider clock)
{
    private const string BaseUrl = "https://www.cbr-xml-daily.ru";
    private const string DailyUrl = BaseUrl + "/daily_json.js";

    // CBR publishes once per business day; refreshing more often is pointless.
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(6);

    /// <summary>A day counts as covered when a rate exists for it or for one of this many days before it (weekends).</summary>
    public const int BackfillWindowDays = 3;

    /// <summary>Archive requests per run, so a long history is filled in gradually and politely.</summary>
    public const int MaxBackfillPerRun = 30;

    private static readonly TimeSpan BackfillPause = TimeSpan.FromMilliseconds(200);

    // Days the archive has no rate for (weekends, holidays). Kept for the
    // lifetime of the process so they aren't requested on every run.
    private readonly HashSet<DateOnly> _notInArchive = [];

    public static string ArchiveUrl(DateOnly day) =>
        string.Create(CultureInfo.InvariantCulture, $"{BaseUrl}/archive/{day:yyyy}/{day:MM}/{day:dd}/daily_json.js");

    public async Task UpdateRatesAsync(CancellationToken ct)
    {
        try
        {
            using var scope = serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
            var http = httpClientFactory.CreateClient();
            var now = clock.GetUtcNow().UtcDateTime;

            var lastFetched = await db.ExchangeRates
                .OrderByDescending(x => x.FetchedAtUtc)
                .Select(x => (DateTime?)x.FetchedAtUtc)
                .FirstOrDefaultAsync(ct);

            if (lastFetched is null || now - lastFetched.Value >= RefreshInterval)
                await UpdateLatestAsync(db, http, now, ct);

            await BackfillAsync(db, http, now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to update exchange rates");
        }
    }

    private async Task UpdateLatestAsync(ExpensesDbContext db, HttpClient http, DateTime now, CancellationToken ct)
    {
        var json = ParseJson(await http.GetStringAsync(DailyUrl, ct));

        var rubPerUnit = ParseRubPerUnit(json);
        if (rubPerUnit is null)
        {
            logger.LogWarning("CBR response did not contain all supported currencies");
            return;
        }

        var day = ParseDate(json, "Date") ?? DateOnly.FromDateTime(now);
        await SaveDayAsync(db, day, rubPerUnit, now, ct);

        logger.LogInformation(
            "Exchange rates for {Day} updated: 1 USD = {UsdAmd:F2} AMD, 1 RUB = {RubAmd:F3} AMD",
            day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            rubPerUnit["USD"] / rubPerUnit["AMD"],
            rubPerUnit["RUB"] / rubPerUnit["AMD"]);

        // The feed is often already tomorrow's: make sure the previous business day is kept too.
        if (ParseDate(json, "PreviousDate") is { } previous &&
            !await db.ExchangeRates.AnyAsync(x => x.Date == previous, ct))
        {
            await FetchArchiveDayAsync(db, http, previous, now, ct);
        }
    }

    private async Task BackfillAsync(ExpensesDbContext db, HttpClient http, DateTime now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now);
        var todayEnd = now.Date.AddDays(1);

        var transactionDays = await db.Transactions
            .Where(t => t.OccurredAtUtc < todayEnd)
            .Select(t => t.OccurredAtUtc.Date)
            .Distinct()
            .ToListAsync(ct);

        var storedDays = (await db.ExchangeRates
            .Select(x => x.Date)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

        var missing = MissingDays(transactionDays.Select(DateOnly.FromDateTime), storedDays, _notInArchive, today)
            .Take(MaxBackfillPerRun)
            .ToList();

        if (missing.Count == 0)
            return;

        var stored = 0;
        foreach (var day in missing)
        {
            if (await FetchArchiveDayAsync(db, http, day, now, ct))
                stored++;

            await Task.Delay(BackfillPause, ct);
        }

        logger.LogInformation(
            "Exchange rate backfill: requested {Requested} past days, stored {Stored}",
            missing.Count, stored);
    }

    /// <summary>
    /// Days that need a rate from the archive, most recent first: a transaction
    /// day with no stored rate on it or on the <see cref="BackfillWindowDays"/>
    /// days before it, not known to be missing from the archive.
    /// </summary>
    public static IEnumerable<DateOnly> MissingDays(
        IEnumerable<DateOnly> transactionDays,
        IReadOnlySet<DateOnly> storedDays,
        IReadOnlySet<DateOnly> notInArchive,
        DateOnly today) =>
        transactionDays
            .Where(day => day <= today && !notInArchive.Contains(day))
            .Where(day => !Enumerable.Range(0, BackfillWindowDays + 1).Any(back => storedDays.Contains(day.AddDays(-back))))
            .Distinct()
            .OrderDescending();

    /// <summary>Stores the archive's rates for <paramref name="day"/>; false when the archive has none.</summary>
    private async Task<bool> FetchArchiveDayAsync(
        ExpensesDbContext db, HttpClient http, DateOnly day, DateTime now, CancellationToken ct)
    {
        using var response = await http.GetAsync(ArchiveUrl(day), ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            _notInArchive.Add(day);
            return false;
        }

        response.EnsureSuccessStatusCode();

        var json = ParseJson(await response.Content.ReadAsStringAsync(ct));
        var rubPerUnit = ParseRubPerUnit(json);
        if (rubPerUnit is null)
        {
            _notInArchive.Add(day);
            return false;
        }

        var setFor = ParseDate(json, "Date") ?? day;
        await SaveDayAsync(db, setFor, rubPerUnit, now, ct);

        if (setFor != day)
            _notInArchive.Add(day);

        return true;
    }

    /// <summary>Parses the feed keeping dates as text, so "…+03:00" isn't shifted into the server's time zone.</summary>
    public static JObject ParseJson(string text)
    {
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    /// <summary>Returns RUB price of one unit of each supported currency.</summary>
    public static Dictionary<string, decimal>? ParseRubPerUnit(JObject json)
    {
        var result = new Dictionary<string, decimal> { ["RUB"] = 1m };

        foreach (var code in Currencies.Supported.Where(c => c != "RUB"))
        {
            var valute = json["Valute"]?[code];
            var value = valute?["Value"]?.Value<decimal?>();
            var nominal = valute?["Nominal"]?.Value<decimal?>() ?? 1m;

            if (value is null or <= 0 || nominal <= 0)
                return null;

            result[code] = value.Value / nominal;
        }

        return result;
    }

    /// <summary>The calendar day (Moscow time, as published) of a date field such as "2025-01-10T11:30:00+03:00".</summary>
    public static DateOnly? ParseDate(JObject json, string field)
    {
        var token = json[field];
        if (token is null)
            return null;

        var text = token.Type == JTokenType.Date
            ? token.Value<DateTimeOffset>().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : token.Value<string>();

        return text is { Length: >= 10 } &&
               DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;
    }

    /// <summary>Replaces the rates of one day with a rate for every pair of supported currencies.</summary>
    private static async Task SaveDayAsync(
        ExpensesDbContext db,
        DateOnly day,
        Dictionary<string, decimal> rubPerUnit,
        DateTime now,
        CancellationToken ct)
    {
        var rates = new List<ExchangeRate>();

        foreach (var from in Currencies.Supported)
        foreach (var to in Currencies.Supported)
        {
            if (from == to)
                continue;

            rates.Add(new ExchangeRate
            {
                Date = day,
                FromCurrency = from,
                ToCurrency = to,
                Rate = decimal.Round(rubPerUnit[from] / rubPerUnit[to], 8),
                FetchedAtUtc = now
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.ExchangeRates.Where(x => x.Date == day).ExecuteDeleteAsync(ct);
        db.ExchangeRates.AddRange(rates);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
    }
}
