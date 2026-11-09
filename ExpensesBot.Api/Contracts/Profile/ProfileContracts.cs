namespace ExpensesBot.Api.Contracts.Profile;

public sealed record SetCurrencyRequest(string Currency);

/// <param name="WalletId">A shared wallet the user is a member of, or null for personal.</param>
public sealed record SetDefaultWalletRequest(long? WalletId);

/// <param name="AccountId">An active account the user can use, or null for none.</param>
public sealed record SetDefaultAccountRequest(long? AccountId);

/// <param name="Mode">"each" (a message per entry), "digest" (an evening summary) or "off".</param>
public sealed record SetWalletAlertsRequest(string Mode);

public sealed record SetLanguageRequest(string Language);

public sealed record UserProfileResponse(
    long Id,
    string? DisplayName,
    string DisplayCurrency,
    string EntryCurrency,
    long TotalTransactions,
    long TotalCategories,
    string Language,
    long? DefaultWalletId = null,
    string WalletAlerts = "each",
    long? DefaultAccountId = null,
    bool IsAdmin = false)
{
    /// <summary>The display currency under its old name, for Mini App builds from before the split.</summary>
    public string DefaultCurrency => DisplayCurrency;
}
