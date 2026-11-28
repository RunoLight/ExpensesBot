using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// The Moscow Exchange's public ISS API (iss.moex.com, no key): where a ticker trades, its price,
/// its dividends or coupons. Every answer is a set of blocks, each a list of column names and rows:
/// <c>{"marketdata": {"columns": ["SECID", "LAST"], "data": [["SBER", 310.5]]}}</c>. The parsers
/// read columns by name, so a column the exchange adds or drops doesn't break them.
/// </summary>
public static partial class MoexIss
{
    public const string HttpClientName = "moex";

    private const string BaseUrl = "https://iss.moex.com/iss";

    /// <summary>A ticker as the exchange writes it: SBER, SU26238RMFS4, TMOS, RU000A0JX0J2.</summary>
    public static bool IsTicker(string? ticker) => ticker is not null && TickerPattern().IsMatch(ticker);

    public static string? Normalize(string? ticker) =>
        string.IsNullOrWhiteSpace(ticker) ? null : ticker.Trim().ToUpperInvariant();

    public static string BoardsUrl(string ticker) =>
        $"{BaseUrl}/securities/{Uri.EscapeDataString(ticker)}.json?iss.meta=off&iss.only=boards" +
        "&boards.columns=secid,boardid,market,engine,is_primary,is_traded,currencyid";

    public static string QuoteUrl(string engine, string market, string board, string ticker) =>
        $"{BaseUrl}/engines/{engine}/markets/{market}/boards/{board}/securities/{Uri.EscapeDataString(ticker)}.json" +
        "?iss.meta=off&iss.only=securities,marketdata" +
        "&securities.columns=SECID,SHORTNAME,PREVPRICE,FACEVALUE,FACEUNIT,ACCRUEDINT,CURRENCYID" +
        "&marketdata.columns=SECID,LAST,MARKETPRICE,LCURRENTPRICE";

    public static string DividendsUrl(string ticker) =>
        $"{BaseUrl}/securities/{Uri.EscapeDataString(ticker)}/dividends.json?iss.meta=off";

    public static string CouponsUrl(string ticker) =>
        $"{BaseUrl}/statistics/engines/stock/markets/bonds/bondization/{Uri.EscapeDataString(ticker)}.json" +
        "?iss.meta=off&iss.only=coupons&coupons.columns=coupondate,value,faceunit&limit=unlimited";

    /// <summary>Where a security trades: its primary board (or the first traded one).</summary>
    public sealed record Board(string Engine, string Market, string BoardId);

    /// <summary>A unit's price and what the exchange calls the security.</summary>
    public sealed record Quote(string Name, decimal Price, string Currency);

    /// <summary>A dividend or coupon per unit, paid to those holding it at the end of <see cref="Date"/>.</summary>
    public sealed record Payout(DateOnly Date, decimal PerUnit, string Currency);

    public static Board? ParseBoards(string json)
    {
        var rows = Rows(json, "boards");
        var row = rows.FirstOrDefault(r => Int(r, "is_primary") == 1 && Int(r, "is_traded") != 0)
                  ?? rows.FirstOrDefault(r => Int(r, "is_traded") == 1);

        return row is not null &&
               Text(row, "engine") is { } engine && Text(row, "market") is { } market && Text(row, "boardid") is { } board
            ? new Board(engine, market, board)
            : null;
    }

    /// <summary>
    /// The latest trade, else the exchange's market price, else yesterday's close. A bond's price is a
    /// percent of its face value; the coupon accrued so far is added, since a buyer pays it too.
    /// </summary>
    public static Quote? ParseQuote(string json, string market)
    {
        var security = Rows(json, "securities").FirstOrDefault();
        if (security is null)
            return null;

        var data = Rows(json, "marketdata").FirstOrDefault();
        var price = Positive(data, "LAST") ?? Positive(data, "MARKETPRICE") ?? Positive(data, "LCURRENTPRICE") ?? Positive(security, "PREVPRICE");
        if (price is not { } p)
            return null;

        var bond = market == "bonds";
        var currency = CurrencyOf(Text(security, bond ? "FACEUNIT" : "CURRENCYID") ?? Text(security, "CURRENCYID"));
        if (currency is null)
            return null;

        if (bond)
        {
            if (Positive(security, "FACEVALUE") is not { } face)
                return null;
            p = Math.Round(p * face / 100m + (Number(security, "ACCRUEDINT") ?? 0), 4);
        }

        return new Quote(Text(security, "SHORTNAME") ?? "", p, currency);
    }

    public static List<Payout> ParseDividends(string json) =>
        Rows(json, "dividends")
            .Select(r => Date(r, "registryclosedate") is { } date && Positive(r, "value") is { } value && CurrencyOf(Text(r, "currencyid")) is { } currency
                ? new Payout(date, value, currency)
                : null)
            .OfType<Payout>()
            .ToList();

    public static List<Payout> ParseCoupons(string json) =>
        Rows(json, "coupons")
            .Select(r => Date(r, "coupondate") is { } date && Positive(r, "value") is { } value && CurrencyOf(Text(r, "faceunit")) is { } currency
                ? new Payout(date, value, currency)
                : null)
            .OfType<Payout>()
            .ToList();

    /// <summary>The first payout on or after <paramref name="today"/>.</summary>
    public static Payout? Next(IEnumerable<Payout> payouts, DateOnly today) =>
        payouts.Where(p => p.Date >= today).OrderBy(p => p.Date).FirstOrDefault();

    /// <summary>
    /// Everything about a ticker in one go: the board, the price, the next payout. Null when the
    /// exchange doesn't know the ticker, has no price for it, or quotes it in a currency the app doesn't keep.
    /// </summary>
    public static async Task<SecurityQuote?> FetchAsync(HttpClient http, string ticker, DateTime nowUtc, CancellationToken ct)
    {
        var board = ParseBoards(await http.GetStringAsync(BoardsUrl(ticker), ct));
        if (board is null)
            return null;

        var quote = ParseQuote(await http.GetStringAsync(QuoteUrl(board.Engine, board.Market, board.BoardId, ticker), ct), board.Market);
        if (quote is null)
            return null;

        var today = MoscowToday(nowUtc);
        Payout? next = null;
        try
        {
            var payouts = board.Market == "bonds"
                ? ParseCoupons(await http.GetStringAsync(CouponsUrl(ticker), ct))
                : ParseDividends(await http.GetStringAsync(DividendsUrl(ticker), ct));
            next = Next(payouts.Where(p => p.Currency == quote.Currency), today);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            // The price is what matters; the payout can wait for the next refresh.
        }

        return new SecurityQuote
        {
            Ticker = ticker,
            Name = quote.Name.Length > Asset.MaxNameLength ? quote.Name[..Asset.MaxNameLength] : quote.Name,
            Market = board.Market,
            Board = board.BoardId,
            Currency = quote.Currency,
            Price = quote.Price,
            PriceDate = today,
            NextPayoutDate = next?.Date,
            NextPayout = next?.PerUnit,
            UpdatedAtUtc = nowUtc
        };
    }

    /// <summary>The exchange's own day: a price at 01:00 Moscow time is that day's.</summary>
    public static DateOnly MoscowToday(DateTime nowUtc) => DateOnly.FromDateTime(nowUtc.AddHours(3));

    // The exchange writes roubles as SUR (and sometimes RUR).
    private static string? CurrencyOf(string? code) => code?.ToUpperInvariant() switch
    {
        "SUR" or "RUR" or "RUB" => "RUB",
        "USD" => "USD",
        "AMD" => "AMD",
        _ => null
    };

    private static List<Dictionary<string, JsonElement>> Rows(string json, string block)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty(block, out var section) ||
            !section.TryGetProperty("columns", out var columns) ||
            !section.TryGetProperty("data", out var data))
            return [];

        var names = columns.EnumerateArray().Select(c => c.GetString() ?? "").ToList();
        return data.EnumerateArray()
            .Select(row => row.EnumerateArray()
                .Select((value, i) => (Name: i < names.Count ? names[i] : "", Value: value.Clone()))
                .Where(x => x.Name.Length > 0)
                .ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    private static string? Text(Dictionary<string, JsonElement> row, string column) =>
        row.TryGetValue(column, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    private static decimal? Number(Dictionary<string, JsonElement>? row, string column)
    {
        if (row is null || !row.TryGetValue(column, out var v))
            return null;

        return v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetDecimal(out var d) => d,
            JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) => d,
            _ => null
        };
    }

    private static decimal? Positive(Dictionary<string, JsonElement>? row, string column) =>
        Number(row, column) is > 0 and var n ? n : null;

    private static int? Int(Dictionary<string, JsonElement> row, string column) =>
        Number(row, column) is { } n ? (int)n : null;

    private static DateOnly? Date(Dictionary<string, JsonElement> row, string column) =>
        Text(row, column) is { } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]{0,19}$")]
    private static partial Regex TickerPattern();
}

/// <summary>Securities held as assets: their value follows the exchange's price.</summary>
public static class Holdings
{
    /// <summary>How old a price may be before it's asked for again.</summary>
    public static readonly TimeSpan QuoteMaxAge = TimeSpan.FromHours(1);

    /// <summary>What <paramref name="quantity"/> units are worth at <paramref name="price"/>, in minor units.</summary>
    public static long ValueMinor(decimal quantity, decimal price) =>
        (long)Math.Round(quantity * price * 100m, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The stored quote of a ticker, refreshed from the exchange when it's older than
    /// <see cref="QuoteMaxAge"/>. When the exchange can't be reached, the stored one (if any) is used.
    /// The caller saves.
    /// </summary>
    public static async Task<SecurityQuote?> QuoteAsync(ExpensesDbContext db, HttpClient http, string ticker, DateTime nowUtc, CancellationToken ct)
    {
        var stored = await db.SecurityQuotes.FirstOrDefaultAsync(q => q.Ticker == ticker, ct);
        if (stored is not null && nowUtc - stored.UpdatedAtUtc < QuoteMaxAge)
            return stored;

        SecurityQuote? fresh;
        try
        {
            fresh = await MoexIss.FetchAsync(http, ticker, nowUtc, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            return stored;
        }

        if (fresh is null)
            return stored;

        if (stored is null)
        {
            db.SecurityQuotes.Add(fresh);
            return fresh;
        }

        stored.Name = fresh.Name;
        stored.Market = fresh.Market;
        stored.Board = fresh.Board;
        stored.Currency = fresh.Currency;
        stored.Price = fresh.Price;
        stored.PriceDate = fresh.PriceDate;
        stored.NextPayoutDate = fresh.NextPayoutDate;
        stored.NextPayout = fresh.NextPayout;
        stored.UpdatedAtUtc = fresh.UpdatedAtUtc;
        return stored;
    }

    /// <summary>
    /// Today's valuation of every asset holding the ticker: units × price (one per day, replaced
    /// as the price moves). Assets in another currency than the quote are left alone. The caller saves.
    /// </summary>
    public static async Task<int> RevalueAsync(ExpensesDbContext db, SecurityQuote quote, DateOnly today, CancellationToken ct)
    {
        var assets = await db.Assets
            .Include(a => a.Valuations.Where(v => v.Date == today))
            .Where(a => a.Ticker == quote.Ticker && !a.IsArchived && a.Currency == quote.Currency)
            .ToListAsync(ct);

        foreach (var asset in assets)
            SetValue(asset, ValueMinor(asset.Quantity, quote.Price), today);

        return assets.Count;
    }

    /// <summary>The asset's valuation for the day, added or replaced. Needs that day's valuation loaded.</summary>
    public static void SetValue(Asset asset, long valueMinor, DateOnly date)
    {
        var valuation = asset.Valuations.FirstOrDefault(v => v.Date == date);
        if (valuation is null)
            asset.Valuations.Add(new AssetValuation { Date = date, ValueMinor = valueMinor });
        else
            valuation.ValueMinor = valueMinor;
    }

    /// <summary>
    /// A buy (positive units) or a sell (negative): units and cost change, and the cost of what was
    /// sold is returned so the gain can be told. Selling more than is held isn't allowed.
    /// </summary>
    public static (bool Ok, long SoldCostMinor) Trade(Asset asset, decimal units, long amountMinor)
    {
        if (units == 0 || amountMinor < 0)
            return (false, 0);

        if (units > 0)
        {
            asset.Quantity += units;
            asset.CostMinor += amountMinor;
            return (true, 0);
        }

        var sold = -units;
        if (sold > asset.Quantity)
            return (false, 0);

        var soldCost = asset.Quantity == 0 ? 0 : (long)Math.Round(asset.CostMinor * (sold / asset.Quantity), MidpointRounding.AwayFromZero);
        asset.Quantity -= sold;
        asset.CostMinor -= soldCost;
        if (asset.Quantity == 0)
            asset.CostMinor = 0;

        return (true, soldCost);
    }
}
