using System.Globalization;
using System.Text.RegularExpressions;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>What a photographed receipt says: the total, and where and when if it tells.</summary>
public sealed record Receipt(long AmountMinor, string? Currency, TransactionType Type, string? Merchant, DateTime? OccurredAt);

/// <summary>
/// Receipts: the QR code every Russian fiscal receipt carries, and the one-line form the bot
/// shows a read receipt in, which the following buttons read back — the bot keeps no state.
/// </summary>
public static partial class Receipts
{
    /// <summary>Starts the bot's line about a receipt it read from a photo.</summary>
    public const string LinePrefix = "🧾 ";

    /// <summary>
    /// The QR of a Russian fiscal receipt (ФНС): <c>t=20240115T1830&amp;s=1234.50&amp;fn=…&amp;i=…&amp;fp=…&amp;n=1</c>.
    /// <c>s</c> is the total in roubles, <c>t</c> the local time, <c>n</c> the operation: 1 a sale (the
    /// buyer's expense), 2 its refund (income), 3 and 4 the seller's side.
    /// </summary>
    public static bool TryParseFnsQr(string? text, out Receipt receipt)
    {
        receipt = null!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 300 || !text.Contains("fn=", StringComparison.Ordinal))
            return false;

        var fields = text.Trim().Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First()[1].Trim());

        if (!fields.TryGetValue("s", out var sum) ||
            !decimal.TryParse(sum, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total) ||
            total <= 0 || total > StatementParser.MaxAmount)
            return false;

        var type = fields.GetValueOrDefault("n") switch
        {
            "2" => TransactionType.Income,
            null or "1" => TransactionType.Expense,
            _ => (TransactionType?)null
        };
        if (type is null)
            return false;

        DateTime? at = fields.TryGetValue("t", out var t) &&
                       DateTime.TryParseExact(t, ["yyyyMMdd'T'HHmm", "yyyyMMdd'T'HHmmss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? local
            : null;

        receipt = new Receipt((long)Math.Round(total * 100m, MidpointRounding.AwayFromZero), "RUB", type.Value, null, at);
        return true;
    }

    /// <summary>"🧾 1234.50 RUB · SAS Supermarket · 2026-11-28 18:30" (a refund ends with "· refund").</summary>
    public static string Line(Receipt receipt)
    {
        var parts = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"{receipt.AmountMinor / 100m:0.00}") + (receipt.Currency is { } c ? " " + c : "")
        };
        if (!string.IsNullOrWhiteSpace(receipt.Merchant))
            parts.Add(Clean(receipt.Merchant));
        if (receipt.OccurredAt is { } at)
            parts.Add(at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        if (receipt.Type == TransactionType.Income)
            parts.Add(RefundWord);

        return LinePrefix + string.Join(Separator, parts);
    }

    /// <summary>The bot's line read back; the time is the receipt's own (local), as printed.</summary>
    public static bool TryParseLine(string? text, out Receipt receipt)
    {
        receipt = null!;
        if (text is null || !text.StartsWith(LinePrefix, StringComparison.Ordinal))
            return false;

        var parts = text[LinePrefix.Length..].Split(Separator).Select(p => p.Trim()).ToList();
        var amount = AmountPart().Match(parts.FirstOrDefault() ?? "");
        if (!amount.Success || !decimal.TryParse(amount.Groups["n"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total))
            return false;

        string? currency = amount.Groups["c"].Success && Currencies.TryNormalize(amount.Groups["c"].Value, out var code) ? code : null;
        var refund = parts.Count > 1 && parts[^1] == RefundWord;
        if (refund)
            parts.RemoveAt(parts.Count - 1);

        DateTime? at = parts.Count > 1 &&
                       DateTime.TryParseExact(parts[^1], "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)
            ? when
            : null;
        if (at is not null)
            parts.RemoveAt(parts.Count - 1);

        var merchant = parts.Count > 1 ? parts[1] : null;
        receipt = new Receipt((long)Math.Round(total * 100m, MidpointRounding.AwayFromZero), currency,
            refund ? TransactionType.Income : TransactionType.Expense, merchant, at);
        return receipt.AmountMinor > 0;
    }

    /// <summary>The receipt as a bank message, so it takes the bank message's road: duplicates, category, date.</summary>
    public static BankMessage AsBankMessage(Receipt receipt) =>
        new(receipt.AmountMinor, receipt.Currency, receipt.Type, receipt.Merchant, null, null, null, receipt.OccurredAt, null);

    private const string Separator = " · ";
    private const string RefundWord = "refund";

    // A merchant's name keeps to one line and can't fake the separator.
    private static string Clean(string merchant)
    {
        var flat = Regex.Replace(merchant.Replace(Separator.Trim(), " "), @"\s+", " ").Trim();
        return flat.Length > 60 ? flat[..60] : flat;
    }

    [GeneratedRegex(@"^(?<n>\d+(\.\d{1,2})?)(\s+(?<c>[A-Z]{3}))?$")]
    private static partial Regex AmountPart();
}
