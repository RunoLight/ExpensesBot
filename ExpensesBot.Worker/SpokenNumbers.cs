using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ExpensesBot.Worker;

/// <summary>
/// Numbers said in words, as a transcription may write them, turned into digits:
/// "полторы тысячи кофе" → "1500 кофе", "две тысячи триста такси" → "2300 такси",
/// "fifteen hundred coffee" → "1500 coffee". Text that already has digits is left alone.
/// </summary>
public static partial class SpokenNumbers
{
    private static readonly Dictionary<string, decimal> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ноль"] = 0, ["один"] = 1, ["одна"] = 1, ["одну"] = 1, ["два"] = 2, ["две"] = 2, ["три"] = 3, ["четыре"] = 4, ["пять"] = 5,
        ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9, ["десять"] = 10, ["одиннадцать"] = 11, ["двенадцать"] = 12,
        ["тринадцать"] = 13, ["четырнадцать"] = 14, ["пятнадцать"] = 15, ["шестнадцать"] = 16, ["семнадцать"] = 17,
        ["восемнадцать"] = 18, ["девятнадцать"] = 19, ["двадцать"] = 20, ["тридцать"] = 30, ["сорок"] = 40, ["пятьдесят"] = 50,
        ["шестьдесят"] = 60, ["семьдесят"] = 70, ["восемьдесят"] = 80, ["девяносто"] = 90, ["сто"] = 100, ["двести"] = 200,
        ["триста"] = 300, ["четыреста"] = 400, ["пятьсот"] = 500, ["шестьсот"] = 600, ["семьсот"] = 700, ["восемьсот"] = 800,
        ["девятьсот"] = 900, ["полторы"] = 1.5m, ["полтора"] = 1.5m,
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15,
        ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40,
        ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90, ["a"] = 1
    };

    private static readonly Dictionary<string, decimal> Scales = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hundred"] = 100, ["тысяча"] = 1000, ["тысячи"] = 1000, ["тысяч"] = 1000, ["тысячу"] = 1000, ["тыща"] = 1000, ["тыщи"] = 1000,
        ["thousand"] = 1000, ["миллион"] = 1_000_000, ["миллиона"] = 1_000_000, ["миллионов"] = 1_000_000, ["million"] = 1_000_000
    };

    [GeneratedRegex(@"[\p{L}]+|[^\p{L}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    public static string Normalize(string text)
    {
        if (text.Any(char.IsDigit))
            return text;

        var tokens = Tokens().Matches(text).Select(m => m.Value).ToList();
        var output = new StringBuilder();
        for (var i = 0; i < tokens.Count;)
        {
            if (!IsNumberWord(tokens[i]) || (tokens[i].Equals("a", StringComparison.OrdinalIgnoreCase) && !NextIsScale(tokens, i)))
            {
                output.Append(tokens[i++]);
                continue;
            }

            decimal total = 0, current = 0;
            var end = i;
            for (var j = i; j < tokens.Count; j++)
            {
                var token = tokens[j];
                if (string.IsNullOrWhiteSpace(token) || token == "-")
                    continue;

                if (Units.TryGetValue(token, out var unit))
                    current += unit;
                else if (Scales.TryGetValue(token, out var scale))
                {
                    if (scale == 100)
                        current = (current == 0 ? 1 : current) * 100;
                    else
                    {
                        total += (current == 0 ? 1 : current) * scale;
                        current = 0;
                    }
                }
                else
                    break;

                end = j + 1;
            }

            output.Append((total + current).ToString("0.##", CultureInfo.InvariantCulture));
            i = end;
        }

        return output.ToString();
    }

    private static bool IsNumberWord(string token) => Units.ContainsKey(token) || Scales.ContainsKey(token);

    private static bool NextIsScale(List<string> tokens, int i) =>
        tokens.Skip(i + 1).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) is { } next && Scales.ContainsKey(next);
}
