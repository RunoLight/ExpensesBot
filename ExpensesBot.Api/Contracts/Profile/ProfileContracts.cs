namespace ExpensesBot.Api.Contracts.Profile;

public sealed record SetCurrencyRequest(string Currency);

/// <param name="WalletId">A shared wallet the user is a member of, or null for personal.</param>
public sealed record SetDefaultWalletRequest(long? WalletId);

public sealed record SetLanguageRequest(string Language);

public sealed record UserProfileResponse(
    long Id,
    string? DisplayName,
    string DisplayCurrency,
    string EntryCurrency,
    long TotalTransactions,
    long TotalCategories,
    string Language,
    long? DefaultWalletId = null)
{
    /// <summary>The display currency under its old name, for Mini App builds from before the split.</summary>
    public string DefaultCurrency => DisplayCurrency;
}
