namespace ExpensesBot.Client.Models;

/// <param name="WalletId">The shared wallet the category belongs to; null for a personal one.</param>
public sealed record CategoryDto(
    long Id,
    string Name,
    string? Icon,
    bool IsArchived,
    long? WalletId = null);

public static class CategoryListExtensions
{
    public const string DefaultIcon = "📦";

    public static string IconFor(this IEnumerable<CategoryDto> categories, long? categoryId) =>
        categories.FirstOrDefault(c => c.Id == categoryId)?.Icon ?? DefaultIcon;

    /// <summary>The categories of one book: a shared wallet's, or personal ones for null.</summary>
    public static List<CategoryDto> InBook(this IEnumerable<CategoryDto> categories, long? walletId) =>
        categories.Where(c => c.WalletId == walletId).ToList();

    /// <summary>
    /// The category to keep when an entry moves to another book: the one with the same
    /// name there (as the server would pick), or none.
    /// </summary>
    public static long? TwinIn(this IReadOnlyCollection<CategoryDto> categories, long? categoryId, long? walletId)
    {
        var current = categories.FirstOrDefault(c => c.Id == categoryId);
        if (current is null || current.WalletId == walletId)
            return current?.Id;

        return categories
            .Where(c => c.WalletId == walletId && string.Equals(c.Name, current.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.IsArchived)
            .FirstOrDefault()?.Id;
    }

    /// <summary>Categories that can be picked in a form: active ones plus the currently selected one.</summary>
    public static IEnumerable<CategoryDto> Selectable(this IEnumerable<CategoryDto> categories, long? selectedId = null) =>
        categories.Where(c => !c.IsArchived || c.Id == selectedId);
}
