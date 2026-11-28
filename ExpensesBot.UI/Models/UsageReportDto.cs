namespace ExpensesBot.UI.Models;

/// <summary>How many users got as far as a first step ("signup", "entry", "accounts", "plan", "capture", "capital").</summary>
public sealed record UsageFunnelStepDto(string Step, int Users);

public sealed record UsageDayDto(DateOnly Date, int ActiveUsers, int AppUsers, int BotUsers, int NewUsers, int Entries);

/// <param name="Retention">Share of the cohort active in week 1, 2, … after signing up.</param>
public sealed record UsageCohortDto(DateOnly WeekStart, int Users, List<double> Retention);

/// <summary>The developer's usage statistics (GET /admin/stats): aggregate counts only.</summary>
public sealed record UsageReportDto(
    DateTime GeneratedAtUtc,
    int TotalUsers,
    int NewUsers7,
    int NewUsers30,
    int ActiveToday,
    int Active7,
    int Active30,
    int AppUsers30,
    int BotUsers30,
    int EntriesTotal,
    int Entries30,
    Dictionary<string, int> EntriesBySource30,
    List<UsageDayDto> Days,
    List<UsageCohortDto> Cohorts,
    Dictionary<string, int> FeatureUsers,
    int Wallets,
    int SharedWallets,
    int ActiveFamilies7,
    Dictionary<string, int> Languages,
    Dictionary<string, int> DisplayCurrencies,
    int Feedback30,
    List<UsageFunnelStepDto>? Funnel = null);
