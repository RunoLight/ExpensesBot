namespace ExpensesBot.UI.Models;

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

    /// <summary>Distinct in both themes, and apart from each other in hue: no two pinks side by side.</summary>
    public static readonly IReadOnlyList<string> Palette =
        ["#3b82f6", "#f97316", "#10b981", "#eab308", "#8b5cf6", "#ef4444", "#06b6d4", "#ec4899", "#84cc16", "#a16207"];

    /// <summary>Entries without a category, and anything the list doesn't know.</summary>
    public const string NoCategoryColor = "#a8b3cc";

    /// <summary>
    /// A category's colour, the same in every chart: by the category's place among its book's categories
    /// (oldest first), so it stays put while categories are added after it.
    /// </summary>
    public static string ColorFor(this IEnumerable<CategoryDto> categories, long? categoryId)
    {
        if (categoryId is null)
            return NoCategoryColor;

        var list = categories as IReadOnlyCollection<CategoryDto> ?? categories.ToList();
        var category = list.FirstOrDefault(c => c.Id == categoryId);
        if (category is null)
            return NoCategoryColor;

        var index = list.Where(c => c.WalletId == category.WalletId).OrderBy(c => c.Id).TakeWhile(c => c.Id != categoryId).Count();
        return Palette[index % Palette.Count];
    }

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
