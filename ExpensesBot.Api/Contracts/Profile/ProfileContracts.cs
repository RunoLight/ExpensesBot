namespace ExpensesBot.Api.Contracts.Profile;

public sealed record SetCurrencyRequest(string Currency);

/// <param name="WalletId">A shared wallet the user is a member of, or null for personal.</param>
public sealed record SetDefaultWalletRequest(long? WalletId);

/// <param name="AccountId">An active account the user can use, or null for none.</param>
public sealed record SetDefaultAccountRequest(long? AccountId);

/// <param name="Mode">"each" (a message per entry), "digest" (an evening summary) or "off".</param>
public sealed record SetWalletAlertsRequest(string Mode);

public sealed record SetLanguageRequest(string Language);

/// <param name="Weekly">The Sunday summary of the week.</param>
/// <param name="Monthly">The summary of the month on the 1st, with a suggestion to reconcile.</param>
public sealed record SetReportsRequest(bool Weekly, bool Monthly);

/// <param name="Steps">"entry", "accounts", "plan", "capture", "capital" — in the order they pay off.</param>
/// <param name="Hidden">The user hid the checklist.</param>
public sealed record OnboardingResponse(List<OnboardingStepResponse> Steps, bool Hidden);

public sealed record OnboardingStepResponse(string Step, bool Done);

public sealed record SetOnboardingRequest(bool Hidden);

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
    bool IsAdmin = false,
    bool WeeklyReport = true,
    bool MonthlyReport = true)
{
    /// <summary>The display currency under its old name, for Mini App builds from before the split.</summary>
    public string DefaultCurrency => DisplayCurrency;
}
