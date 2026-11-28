namespace ExpensesBot.UI.Models;

/// <param name="DefaultCurrency">The display currency under its pre-split name, sent by every API version.</param>
public sealed record UserProfileDto(
    long Id,
    string? DisplayName,
    string? DefaultCurrency,
    long TotalTransactions,
    long TotalCategories,
    string Language = "en",
    string? DisplayCurrency = null,
    string? EntryCurrency = null,
    long? DefaultWalletId = null,
    string? WalletAlerts = null,
    long? DefaultAccountId = null,
    bool IsAdmin = false,
    bool WeeklyReport = true,
    bool MonthlyReport = true)
{
    /// <summary>Totals and conversions are shown in it.</summary>
    public string ShownIn => DisplayCurrency ?? DefaultCurrency ?? "AMD";

    /// <summary>New transactions default to it.</summary>
    public string RecordedIn => EntryCurrency ?? ShownIn;
}
