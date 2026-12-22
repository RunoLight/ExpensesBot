using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Data;
using ExpensesBot.Worker;

namespace ExpensesBot.Benchmarks;

/// <summary>
/// The pure functions every message and request goes through: what one call costs and allocates.
/// They run on a small server, so allocations matter as much as time.
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class ParsingBenchmarks
{
    private const string BotToken = "123456:BENCHMARK-token";

    private const string Sms = "PURCHASE 5,000.00 AMD, CARD ****1234, SAS SUPERMARKET, 28.11.2026 12:34, BALANCE 100,000.00 AMD";
    private const string SmsRu = "Покупка, карта *4321. 750 RUB. YANDEX.TAXI. Доступно 15 230,50 RUB";

    private const string Quote = """
        {"securities": {"columns": ["SECID", "SHORTNAME", "PREVPRICE", "FACEVALUE", "FACEUNIT", "ACCRUEDINT", "CURRENCYID"],
           "data": [["SU26238RMFS4", "ОФЗ 26238", 58.1, 1000, "SUR", 12.34, "SUR"]]},
         "marketdata": {"columns": ["SECID", "LAST", "MARKETPRICE", "LCURRENTPRICE"], "data": [["SU26238RMFS4", 58.3, 58.4, null]]}}
        """;

    private static readonly CategoryOption[] Categories =
    [
        new(1, "Продукты", "🛒"), new(2, "Транспорт", "🚕"), new(3, "Дом", "🏠"),
        new(4, "Кафе", "☕"), new(5, "Зарплата", "💼"), new(6, "Другое", "📦")
    ];

    private static readonly (string Note, long CategoryId)[] History =
        Enumerable.Range(0, 200).Select(i => ($"note {i}", (long)(i % 6 + 1))).ToArray();

    private readonly TelegramInitDataValidator validator = new();
    private string initData = "";
    private string statement = "";

    [GlobalSetup]
    public void Setup()
    {
        initData = SignedInitData(42);

        var csv = new StringBuilder("Дата операции;Сумма операции;Валюта;Описание\n");
        for (var i = 0; i < 1000; i++)
            csv.Append(FormattableString.Invariant($"{28 - i % 28:00}.11.2026;-{100 + i},50;RUB;Магазин {i % 37}\n"));
        statement = csv.ToString();
    }

    [Benchmark(Description = "Bot entry: \"1500 кофе\"")]
    public bool BotEntry() => BotEntryParser.TryParse("1500 кофе", out _);

    [Benchmark(Description = "Bot entry: \"+50к зарплата $\"")]
    public bool BotEntryWithMultiplier() => BotEntryParser.TryParse("+50к зарплата $", out _);

    [Benchmark(Description = "Category guess (200 past notes)")]
    public CategoryOption? GuessCategory() => CategoryGuesser.Guess("такси домой", Categories, History);

    [Benchmark(Description = "Bank SMS (English)")]
    public bool BankSms() => BankMessageParser.TryParse(Sms, out _);

    [Benchmark(Description = "Bank push (Russian)")]
    public bool BankPushRu() => BankMessageParser.TryParse(SmsRu, out _);

    [Benchmark(Description = "Telegram initData HMAC check")]
    public bool ValidateInitData() => validator.TryValidate(initData, BotToken, out _);

    [Benchmark(Description = "MOEX bond quote (JSON)")]
    public MoexIss.Quote? MoexQuote() => MoexIss.ParseQuote(Quote, "bonds");

    [Benchmark(Description = "Statement CSV, 1000 rows")]
    public int Statement() => StatementParser.Parse(statement)!.Count;

    [Benchmark(Description = "Mortgage schedule, 240 months")]
    public int LoanSchedule() =>
        LoanMath.Schedule(30_000_000_00, 11m, 309_656_52, new DateOnly(2026, 1, 10), new DateOnly(2026, 12, 10)).Count;

    /// <summary>initData signed as Telegram signs it (see the API tests' TelegramInitData).</summary>
    private static string SignedInitData(long userId)
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ["query_id"] = "AAHdF6IQAAAAAN0XohDhrOrc",
            ["user"] = JsonSerializer.Serialize(new { id = userId, first_name = "Bench", language_code = "ru" })
        };
        var dataCheck = string.Join("\n", fields.Select(x => $"{x.Key}={x.Value}"));
        var secret = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(BotToken));
        var hash = Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(dataCheck))).ToLowerInvariant();
        return string.Join("&", fields.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}")) + "&hash=" + hash;
    }
}
