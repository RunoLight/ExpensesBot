namespace ExpensesBot.UI.Models;

/// <summary>One option of a <c>Picker</c>: its value ("" for none) and what the user reads.</summary>
public sealed record PickerOption(string Value, string Label)
{
    /// <summary>Accounts as options, the way every form shows them: "💳 Ameria Card (AMD)".</summary>
    public static IEnumerable<PickerOption> ForAccounts(IEnumerable<AccountDto> accounts) =>
        accounts.Select(a => new PickerOption(a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), $"{a.Icon} {a.Name} ({a.Currency})"));

    /// <summary>"" when null: the Picker's "none".</summary>
    public static string Of(long? id) => id?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>The id back from a Picker's value; null for "none".</summary>
    public static long? IdFrom(string? value) =>
        long.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;
}
