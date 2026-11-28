using System.Globalization;
using System.Text.RegularExpressions;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>
/// What a bank's SMS or push says: how much, which way, where, from which card, and the
/// balance after it. <see cref="Currency"/> is null when the message names none.
/// </summary>
/// <param name="Merchant">The shop or the sender, as the bank writes it ("PYATEROCHKA", "YEREVAN CITY").</param>
/// <param name="CardSuffix">The card's last four digits ("*1234", "ECMC1234").</param>
/// <param name="BalanceMinor">The balance the bank reports after the operation.</param>
/// <param name="OccurredAt">The day and time in the message, as written (local to the bank).</param>
/// <param name="Bank">The bank, when the message makes it clear.</param>
public sealed record BankMessage(
    long AmountMinor,
    string? Currency,
    TransactionType Type,
    string? Merchant,
    string? CardSuffix,
    long? BalanceMinor,
    string? BalanceCurrency,
    DateTime? OccurredAt,
    string? Bank);

/// <summary>
/// Reads the notifications banks send about card operations — Sber, T-Bank, Ameriabank, ACBA,
/// Ardshinbank, Inecobank and similar — in Russian, English or Armenian. No bank's format is
/// matched exactly: a message is a bank message when it names an operation ("Покупка",
/// "Purchase", "Գնում", "Зачисление", …) and an amount with a currency, and the rest (card,
/// merchant, balance, date) is picked up where it is found. Ordinary chat entries ("1500 кофе")
/// are not bank messages: they name no operation.
/// </summary>
public static partial class BankMessageParser
{
    private const long MaxMinor = 100_000_000_000;

    // Words that say money went out, and words that say it came in. Checked in this order:
    // "отмена покупки" is money back, so refunds and incoming come first.
    private static readonly string[] IncomeWords =
    [
        "зачисление", "зачислен", "поступление", "пополнение", "возврат", "отмена покупки", "перевод от", "входящий перевод",
        "получен перевод", "вам перевели", "зарплата", "кэшбэк", "cashback",
        "credit", "credited", "deposit", "incoming", "received", "refund", "reversal", "top-up", "topup",
        "մուտք", "մուտքագրում", "փոխանցում ստացվել", "վերադարձ"
    ];

    private static readonly string[] ExpenseWords =
    [
        "покупка", "оплата", "списание", "списано", "снятие", "выдача наличных", "перевод", "платёж", "платеж", "плата за",
        "purchase", "payment", "debit", "debited", "withdrawal", "cash withdrawal", "pos", "e-commerce", "transfer", "charge",
        "գնում", "վճարում", "կանխիկացում", "ելք", "փոխանցում"
    ];

    // Words that name an operation without its direction: the amount's sign tells it.
    private static readonly string[] NeutralWords = ["операция", "operation", "транзакция", "transaction", "գործարք"];

    private static readonly (string Word, string Bank)[] Banks =
    [
        ("ameria", "Ameriabank"), ("америа", "Ameriabank"), ("acba", "ACBA Bank"), ("акба", "ACBA Bank"),
        ("ardshin", "Ardshinbank"), ("ардшин", "Ardshinbank"), ("ineco", "Inecobank"), ("инеко", "Inecobank"),
        ("evoca", "Evocabank"), ("idbank", "IDBank"), ("converse", "Converse Bank"),
        ("сбер", "Sber"), ("sber", "Sber"), ("900:", "Sber"), ("т-банк", "T-Bank"), ("тинькофф", "T-Bank"), ("tinkoff", "T-Bank"),
        ("t-bank", "T-Bank"), ("альфа", "Alfa-Bank"), ("alfa", "Alfa-Bank"), ("втб", "VTB"), ("vtb", "VTB")
    ];

    // An amount with its currency: "1 500,00 AMD", "AMD 5,000.00", "1500р", "20.5 USD", "֏1,500".
    private const string Number = @"\d{1,3}(?:[   ,]\d{3})+(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?";
    private const string CurrencyWord = @"AMD|USD|RUB|RUR|EUR|֏|\$|₽|€|руб\.?|р\.?|драм|dram|դր\.?";

    [GeneratedRegex(@"(?<!\d)(?<sign>[+\-−])?\s?(?:(?<pre>" + CurrencyWord + @")\s?(?<num1>" + Number + @")|(?<num2>" + Number + @")\s?(?<post>" + CurrencyWord + @"))(?![\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Amount();

    [GeneratedRegex(@"(?:\*{1,4}|карт[аыеу]?\s*\*?|card\s*\*?|ECMC|MIR-?|VISA|MC|MAES|քարտ\s*\*?)\s?(?<digits>\d{4})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Card();

    [GeneratedRegex(@"(?:баланс|остаток|доступно|balance|available|avail\.?|bal\.?|մնացորդ|հասանելի)\s*:?\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BalanceWord();

    [GeneratedRegex(@"(?<d>\d{2})[./-](?<m>\d{2})[./-](?<y>\d{2,4})(?:[ ,T]+(?<h>\d{1,2}):(?<min>\d{2})(?::\d{2})?)?|(?<y2>\d{4})-(?<m2>\d{2})-(?<d2>\d{2})(?:[ T](?<h2>\d{1,2}):(?<min2>\d{2}))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Date();

    [GeneratedRegex(@"(?<![\d:])(?<h>[01]?\d|2[0-3]):(?<min>[0-5]\d)(?![\d:])", RegexOptions.CultureInvariant)]
    private static partial Regex Time();

    public static bool TryParse(string? text, out BankMessage message)
    {
        message = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1000)
            return false;

        var flat = Regex.Replace(text, @"\s+", " ").Trim();
        var lower = flat.ToLowerInvariant();

        var type = FindType(lower, out var operationIndex);
        if (type is null && !NeutralWords.Any(w => lower.Contains(w, StringComparison.Ordinal)))
            return false;

        // The balance comes after its word; the amount of the operation is the first other amount.
        var balanceAt = BalanceWord().Match(flat);
        var amounts = Amount().Matches(flat).Where(m => !IsInsideDate(flat, m)).ToList();
        var operationAmount = amounts.FirstOrDefault(m => !balanceAt.Success || m.Index < balanceAt.Index || m.Index > balanceAt.Index + 40)
                              ?? amounts.FirstOrDefault();
        if (operationAmount is null || !TryRead(operationAmount, out var amountMinor, out var currency) || amountMinor <= 0)
            return false;

        // A leading minus or plus wins over the words ("−1 500 ₽", "+50 000 ₽").
        var sign = operationAmount.Groups["sign"].Value;
        if (sign is "-" or "−")
            type = TransactionType.Expense;
        else if (sign == "+")
            type = TransactionType.Income;

        // "Операция по карте: 1 500 ₽" says nothing about the direction.
        if (type is null)
            return false;

        long? balance = null;
        string? balanceCurrency = null;
        if (balanceAt.Success &&
            amounts.FirstOrDefault(m => m.Index >= balanceAt.Index + balanceAt.Length - 2 && m != operationAmount) is { } b &&
            TryRead(b, out var balanceMinor, out var bc))
        {
            balance = b.Groups["sign"].Value is "-" or "−" ? -balanceMinor : balanceMinor;
            balanceCurrency = bc ?? currency;
        }

        message = new BankMessage(
            amountMinor,
            currency,
            type!.Value,
            FindMerchant(flat, operationIndex, operationAmount, balanceAt),
            Card().Match(flat) is { Success: true } card ? card.Groups["digits"].Value : null,
            balance,
            balanceCurrency,
            FindDate(flat),
            Banks.FirstOrDefault(b => lower.Contains(b.Word, StringComparison.Ordinal)).Bank);
        return true;
    }

    // Words that sound like an operation but only describe the card or the account:
    // "credit card", "available credit limit", "кредитная карта".
    private static readonly string[] ContextPhrases =
    [
        "credit card", "credit limit", "available credit", "credit line", "debit card",
        "кредитная карта", "кредитной карты", "кредитной карте", "кредитный лимит", "кредитного лимита", "дебетовая карта", "дебетовой карты"
    ];

    /// <summary>
    /// The operation is the one named first: "Покупка … Кэшбэк 5р" is a purchase, "Credit 300,000 to card" an
    /// incoming payment. At the same position the longer phrase wins ("отмена покупки" over "покупки").
    /// </summary>
    private static TransactionType? FindType(string lower, out int index)
    {
        foreach (var phrase in ContextPhrases)
            lower = lower.Replace(phrase, new string(' ', phrase.Length), StringComparison.Ordinal);

        var found = IncomeWords.Select(w => (Word: w, Type: TransactionType.Income))
            .Concat(ExpenseWords.Select(w => (Word: w, Type: TransactionType.Expense)))
            .Select(x => (x.Word, x.Type, At: IndexOfWord(lower, x.Word)))
            .Where(x => x.At >= 0)
            .OrderBy(x => x.At)
            .ThenByDescending(x => x.Word.Length)
            .FirstOrDefault();

        index = found.Word is null ? -1 : found.At;
        return found.Word is null ? null : found.Type;
    }

    /// <summary>The word as a word: "pos" in "pos 1500", not in "deposit"'s "pos".</summary>
    private static int IndexOfWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var before = at == 0 || !char.IsLetter(text[at - 1]);
            var end = at + word.Length;
            var after = end >= text.Length || !char.IsLetter(text[end]) || word.EndsWith(' ');
            if (before && (after || word.Length >= 6))
                return at;
        }

        return -1;
    }

    private static bool TryRead(Match match, out long minor, out string? currency)
    {
        minor = 0;
        currency = NormalizeCurrency(match.Groups["pre"].Success ? match.Groups["pre"].Value : match.Groups["post"].Value);
        var raw = match.Groups["num1"].Success ? match.Groups["num1"].Value : match.Groups["num2"].Value;
        if (!TryParseNumber(raw, out var value))
            return false;

        minor = (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);
        return minor is > 0 and <= MaxMinor;
    }

    /// <summary>
    /// An amount on its own, as a phone shows it: "₽1,500.00", "1 500,00 ₽", "AMD 5,000", "1500".
    /// The currency is null when the text names none.
    /// </summary>
    public static bool TryParseAmount(string? text, out long minor, out string? currency)
    {
        minor = 0;
        currency = null;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 60)
            return false;

        var flat = Regex.Replace(text, @"\s+", " ").Trim().TrimStart('-', '−', '+').Trim();
        if (Amount().Match(flat) is { Success: true } match)
            return TryRead(match, out minor, out currency) && minor > 0;

        var digits = Regex.Replace(flat, @"[^\d.,  ]", "").Trim();
        if (digits.Length == 0 || !TryParseNumber(digits, out var value) || value <= 0)
            return false;

        minor = (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);
        return minor <= MaxMinor;
    }

    /// <summary>"1 500,00", "5,000.00", "1500.5", "12 345": the last . or , with 1–2 digits after it is the decimal point.</summary>
    public static bool TryParseNumber(string raw, out decimal value)
    {
        var s = raw.Replace(" ", "").Replace(" ", "").Replace(" ", "");
        var lastSeparator = s.LastIndexOfAny(['.', ',']);
        if (lastSeparator >= 0 && s.Length - lastSeparator - 1 is 1 or 2)
            s = s[..lastSeparator].Replace(",", "").Replace(".", "") + "." + s[(lastSeparator + 1)..];
        else
            s = s.Replace(",", "").Replace(".", "");

        // Twenty-nine digits overflow decimal: such a "number" isn't an amount anyway.
        value = 0;
        return s.Length <= 20 && decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static string? NormalizeCurrency(string word) => word.Trim().TrimEnd('.').ToLowerInvariant() switch
    {
        "amd" or "֏" or "драм" or "dram" or "դր" => "AMD",
        "usd" or "$" => "USD",
        "rub" or "rur" or "₽" or "руб" or "р" => "RUB",
        "eur" or "€" => "EUR",
        _ => null
    };

    private static bool IsInsideDate(string text, Match amount) =>
        Date().Matches(text).Any(d => amount.Index >= d.Index && amount.Index < d.Index + d.Length);

    /// <summary>
    /// The merchant is what stands next to the amount and isn't a card, a date, a balance or the
    /// operation word: "Покупка 1500р PYATEROCHKA Баланс…" → "PYATEROCHKA".
    /// </summary>
    private static string? FindMerchant(string flat, int operationIndex, Match amount, Match balanceAt)
    {
        var end = balanceAt.Success && balanceAt.Index > amount.Index ? balanceAt.Index : flat.Length;
        var candidates = new[]
        {
            flat[(amount.Index + amount.Length)..end],
            flat[..amount.Index]
        };

        foreach (var candidate in candidates)
        {
            var cleaned = Card().Replace(candidate, " ");
            cleaned = Date().Replace(cleaned, " ");
            cleaned = Time().Replace(cleaned, " ");
            cleaned = Regex.Replace(cleaned, string.Join("|", IncomeWords.Concat(ExpenseWords).OrderByDescending(w => w.Length).Select(Regex.Escape)), " ",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            cleaned = Regex.Replace(cleaned, @"\b(?:карта|карты|card|счёт|счет|account|по карте|с карты|на карту|uspeshno|успешно|of|from|to|at|в|на|с|от|ամսաթիվ|քարտ)\b", " ",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            cleaned = Regex.Replace(cleaned, @"[;|•]+|\.\s", ",");
            var parts = cleaned.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Trim(' ', '.', ':', '-', '"', '«', '»'))
                .Where(p => p.Length >= 2 && p.Any(char.IsLetter) &&
                            !Banks.Any(b => p.StartsWith(b.Word.TrimEnd(':'), StringComparison.OrdinalIgnoreCase) || p.Equals(b.Bank, StringComparison.OrdinalIgnoreCase)) &&
                            NormalizeCurrency(p) is null &&
                            !NeutralWords.Any(w => p.Contains(w, StringComparison.OrdinalIgnoreCase)) &&
                            !Regex.IsMatch(p, @"^(?:счет|счёт|account)\s+\p{L}{3}$", RegexOptions.IgnoreCase))
                .ToList();

            if (parts.Count > 0)
            {
                var merchant = Regex.Replace(parts[0], @"\s+", " ");
                return merchant.Length > 80 ? merchant[..80] : merchant;
            }
        }

        return null;
    }

    private static DateTime? FindDate(string flat)
    {
        var match = Date().Match(flat);
        if (!match.Success)
            return null;

        int Int(string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

        try
        {
            int year, month, day, hour = 0, minute = 0;
            if (match.Groups["y2"].Success)
            {
                (year, month, day) = (Int("y2"), Int("m2"), Int("d2"));
                if (match.Groups["h2"].Success)
                    (hour, minute) = (Int("h2"), Int("min2"));
            }
            else
            {
                (year, month, day) = (Int("y"), Int("m"), Int("d"));
                if (year < 100)
                    year += 2000;
                if (match.Groups["h"].Success)
                    (hour, minute) = (Int("h"), Int("min"));
                else if (Time().Match(flat[(match.Index + match.Length)..]) is { Success: true } time)
                    (hour, minute) = (int.Parse(time.Groups["h"].Value, CultureInfo.InvariantCulture), int.Parse(time.Groups["min"].Value, CultureInfo.InvariantCulture));
            }

            return new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
