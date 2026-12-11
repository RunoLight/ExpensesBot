using System.Globalization;

namespace ExpensesBot.UI.Models;

public static class Money
{
    /// <summary>
    /// How amounts are written in the current language: "1,500.00" in English, "1 500,00" in Russian.
    /// <see cref="Localization.LanguageState"/> keeps it in step with the UI language. Kept here rather
    /// than in <see cref="CultureInfo.CurrentCulture"/>, so parsing (bank texts, inputs) stays invariant.
    /// Per thread: the app renders on one thread anyway, and tests running side by side don't see each
    /// other's language.
    /// </summary>
    public static NumberFormatInfo Numbers
    {
        get => _numbers ?? NumberFormatInfo.InvariantInfo;
        set => _numbers = value;
    }

    [ThreadStatic]
    private static NumberFormatInfo? _numbers;

    public static readonly IReadOnlyList<string> Currencies = ["AMD", "USD", "RUB"];

    public static long ToMinor(double amount) =>
        (long)Math.Round(amount * 100, 0, MidpointRounding.AwayFromZero);

    public static string Format(long amountMinor) =>
        (amountMinor / 100m).ToString("N2", Numbers);

    /// <summary>Whole units, for dense tables: "1,500" rather than "1,499.90".</summary>
    public static string FormatWhole(long amountMinor) =>
        Math.Round(amountMinor / 100m, 0, MidpointRounding.AwayFromZero).ToString("N0", Numbers);

    /// <summary>"+1,500.00 AMD" for income, "-1,500.00 AMD" for expenses.</summary>
    public static string FormatSigned(long amountMinor, string currency, TransactionType type) =>
        $"{(type == TransactionType.Income ? "+" : "-")}{Format(amountMinor)} {currency}";
}
