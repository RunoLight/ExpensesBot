namespace ExpensesBot.UI.State;

internal static class ListExtensions
{
    /// <summary>Puts the server's version of an item in place of the shown one.</summary>
    public static void Replace<T>(this List<T> items, Predicate<T> match, T updated)
    {
        var index = items.FindIndex(match);
        if (index >= 0)
            items[index] = updated;
    }
}
