using System.Globalization;
using System.Text;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>One operation of a bank statement (or of the app's own CSV export).</summary>
/// <param name="Line">The row's line in the file, counting the header as 1.</param>
/// <param name="Currency">Null when the file has no currency column: the account's (or the user's) is used.</param>
/// <param name="Category">The category's name, when the file has one (the app's own export).</param>
/// <param name="Error">Why the row can't be imported; the other fields are then partly empty.</param>
public sealed record StatementRow(
    int Line,
    DateTime OccurredAtUtc,
    long AmountMinor,
    string? Currency,
    TransactionType Type,
    string? Description,
    string? Category,
    string? Error = null);

/// <summary>
/// Reads CSV statements whatever their bank: the separator (comma, semicolon or tab) and the
/// columns are recognised from the header — a date, either one signed amount or separate
/// debit and credit columns, and optionally the currency, a description, a category, a type
/// and a status (failed operations are left out). The app's own export reads the same way.
/// </summary>
public static class StatementParser
{
    public const int MaxRows = 5000;

    /// <summary>The largest amount a row may have (in major units), as anywhere else in the app.</summary>
    public const decimal MaxAmount = 1_000_000_000m;

    private static readonly char[] Separators = [';', '\t', ','];
    private static readonly string[] DateHeaders = ["дата операции", "дата", "date", "transaction date", "operation date", "posting date", "ամսաթիվ", "время операции"];
    private static readonly string[] AmountHeaders = ["сумма операции", "сумма", "amount", "sum", "գումար", "сумма в валюте операции"];
    private static readonly string[] DebitHeaders = ["расход", "списание", "дебет", "debit", "withdrawal", "outflow", "ելք", "money out"];
    private static readonly string[] CreditHeaders = ["приход", "поступление", "зачисление", "кредит", "credit", "deposit", "inflow", "մուտք", "money in"];
    private static readonly string[] CurrencyHeaders = ["валюта операции", "валюта", "currency", "արժույթ"];
    private static readonly string[] DescriptionHeaders = ["описание", "назначение платежа", "назначение", "description", "details", "merchant", "payee", "получатель", "заметка", "note", "նկարագրություն", "комментарий"];
    private static readonly string[] CategoryHeaders = ["категория", "category", "կատեգորիա"];
    private static readonly string[] TypeHeaders = ["тип", "type", "տեսակ"];
    private static readonly string[] StatusHeaders = ["статус", "status", "կարգավիճակ"];

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ",
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy", "dd.MM.yy", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy",
        "dd-MM-yyyy", "d.M.yyyy", "d.M.yyyy H:mm"
    ];

    /// <summary>The rows, or null when the header says nothing about dates and amounts.</summary>
    public static List<StatementRow>? Parse(string content)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select((text, index) => (Text: text.TrimStart('﻿'), Line: index + 1))
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .ToList();
        if (lines.Count < 2)
            return null;

        var separator = Separators.MaxBy(c => Split(lines[0].Text, c).Count);
        var header = Split(lines[0].Text, separator).Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToList();

        int Find(string[] names) => names.Select(n => header.FindIndex(h => h == n)).FirstOrDefault(i => i >= 0, -1) is var exact and >= 0
            ? exact
            : names.Select(n => header.FindIndex(h => h.StartsWith(n, StringComparison.Ordinal))).FirstOrDefault(i => i >= 0, -1);

        var date = Find(DateHeaders);
        var amount = Find(AmountHeaders);
        var debit = Find(DebitHeaders);
        var credit = Find(CreditHeaders);
        var currency = Find(CurrencyHeaders);
        var description = Find(DescriptionHeaders);
        var category = Find(CategoryHeaders);
        var type = Find(TypeHeaders);
        var status = Find(StatusHeaders);

        if (date < 0 || (amount < 0 && debit < 0 && credit < 0))
            return null;

        var rows = new List<StatementRow>();
        foreach (var (text, line) in lines.Skip(1).Take(MaxRows))
        {
            var cells = Split(text, separator);
            string? Cell(int index) => index >= 0 && index < cells.Count && cells[index].Trim() is { Length: > 0 } value ? value.Trim() : null;

            // A declined or failed operation never happened.
            if (Cell(status)?.ToLowerInvariant() is "failed" or "declined" or "отклонена" or "отменена" or "error")
                continue;

            if (!TryParseDate(Cell(date), out var occurredAt))
            {
                rows.Add(new StatementRow(line, default, 0, null, TransactionType.Expense, Cell(description), null, "date"));
                continue;
            }

            long minor;
            TransactionType direction;
            if (amount >= 0 && TryParseAmount(Cell(amount), out var signed))
            {
                minor = Math.Abs(signed);

                // The type column when there is one (the app's export); otherwise minus is spent, plus is received.
                direction = TypeFrom(Cell(type)) ?? (signed < 0 ? TransactionType.Expense : TransactionType.Income);
            }
            else if (TryParseAmount(Cell(debit), out var spent) && spent != 0)
            {
                minor = Math.Abs(spent);
                direction = TransactionType.Expense;
            }
            else if (TryParseAmount(Cell(credit), out var received) && received != 0)
            {
                minor = Math.Abs(received);
                direction = TransactionType.Income;
            }
            else
            {
                rows.Add(new StatementRow(line, occurredAt, 0, null, TransactionType.Expense, Cell(description), null, "amount"));
                continue;
            }

            if (minor == 0)
            {
                rows.Add(new StatementRow(line, occurredAt, 0, null, direction, Cell(description), null, "amount"));
                continue;
            }

            var code = Cell(currency)?.ToUpperInvariant() switch
            {
                "RUR" or "₽" or "РУБ" or "RUB" => "RUB",
                "֏" or "AMD" or "ДРАМ" => "AMD",
                "$" or "USD" => "USD",
                var other => other
            };

            var note = Cell(description);
            if (note is { Length: > 200 })
                note = note[..200];

            rows.Add(new StatementRow(line, occurredAt, minor, code, direction, Unprotect(note), Unprotect(Cell(category))));
        }

        return rows;
    }

    private static TransactionType? TypeFrom(string? value) => value?.ToLowerInvariant() switch
    {
        "доход" or "income" or "приход" or "credit" or "եկամուտ" => TransactionType.Income,
        "расход" or "expense" or "debit" or "ծախս" => TransactionType.Expense,
        _ => null
    };

    private static bool TryParseDate(string? value, out DateTime utc)
    {
        utc = default;
        if (value is null)
            return false;

        if (!DateTime.TryParseExact(value.Trim('"'), DateFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return false;

        utc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        return true;
    }

    /// <summary>"-1 500,00", "−1,500.00 ₽", "(250.00)", "12345": signed, in minor units.</summary>
    public static bool TryParseAmount(string? value, out long minor)
    {
        minor = 0;
        if (value is null)
            return false;

        var s = value.Trim().Trim('"');
        var negative = s.StartsWith('-') || s.StartsWith('−') || (s.StartsWith('(') && s.EndsWith(')'));
        s = new string(s.Where(c => char.IsDigit(c) || c is '.' or ',' or ' ' or ' ').ToArray()).Trim();
        if (s.Length == 0 || !BankMessageParser.TryParseNumber(s, out var number) || number > MaxAmount)
            return false;

        minor = (long)Math.Round(number * 100m, MidpointRounding.AwayFromZero) * (negative ? -1 : 1);
        return true;
    }

    /// <summary>The app's export guards against formula injection: "'=x" → "=x".</summary>
    private static string? Unprotect(string? value) =>
        value is { Length: > 1 } && value[0] == '\'' && value[1] is '=' or '+' or '-' or '@' ? value[1..] : value;

    /// <summary>Splits one line, honouring quotes and "" escapes.</summary>
    private static List<string> Split(string line, char separator)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == separator && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}
