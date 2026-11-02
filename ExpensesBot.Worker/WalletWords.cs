using ExpensesBot.Data;

namespace ExpensesBot.Worker;

/// <summary>
/// A word at the start or the end of a chat entry that says where this one
/// entry goes: "лично 500 кофе" or "500 coffee personal" keeps it out of the
/// shared wallet, "общее 3000 продукты" puts it in. Both languages work
/// regardless of the user's setting.
/// </summary>
public static class WalletWords
{
    private static readonly HashSet<string> Personal = new(StringComparer.OrdinalIgnoreCase)
    {
        "personal", "лично", "личное", "личная", "личный", "личные"
    };

    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "shared", "family", "общее", "общая", "общий", "общие", "семья", "семейное"
    };

    private static readonly char[] Punctuation = [',', ':', ';', '.', '!', '—', '-'];

    /// <summary>Removes the wallet word, if any, and says which wallet it asked for.</summary>
    public static string Strip(string text, out WalletChoice choice)
    {
        choice = WalletChoice.Default;
        var trimmed = text.Trim();

        var words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
            return trimmed;

        if (Match(words[0]) is { } first)
        {
            choice = first;
            return trimmed[trimmed.IndexOf(words[0], StringComparison.Ordinal)..][words[0].Length..].Trim();
        }

        if (Match(words[^1]) is { } last)
        {
            choice = last;
            return trimmed[..trimmed.LastIndexOf(words[^1], StringComparison.Ordinal)].Trim();
        }

        return trimmed;
    }

    private static WalletChoice? Match(string word)
    {
        var bare = word.Trim(Punctuation);
        return Personal.Contains(bare) ? WalletChoice.Personal
            : Shared.Contains(bare) ? WalletChoice.Shared
            : null;
    }
}
