using ExpensesBot.Api.Contracts.Capital;

namespace ExpensesBot.Api.Contracts.Reports;

/// <summary>
/// Reports of one book in one currency: how money came and went month by month, how the
/// net worth changed and what it is made of, the plan against what happened, and where
/// the balance is heading over the next year.
/// </summary>
/// <param name="Months">The last months, oldest first; the current one is in progress.</param>
/// <param name="AverageIncomeMinor">A month's income on average over the complete months.</param>
/// <param name="AverageExpenseMinor">A month's expenses on average over the complete months.</param>
/// <param name="SavingsRate">The share of income kept over the complete months, percent; null without income.</param>
/// <param name="TopCategories">Expenses of the complete months by category, largest first.</param>
/// <param name="Structure">What the net worth is made of now, by kind and by currency.</param>
/// <param name="Budgets">This month's budgets: the limit against what is spent.</param>
/// <param name="Forecast">The next 12 months of the plan and the expected balance.</param>
/// <param name="RunwayMonths">How many months the money in accounts would last at the average expenses; null without expenses.</param>
public sealed record ReportsResponse(
    string Currency,
    IReadOnlyList<MonthFlowItem> Months,
    long AverageIncomeMinor,
    long AverageExpenseMinor,
    double? SavingsRate,
    IReadOnlyList<CategoryShare> TopCategories,
    IReadOnlyList<NetWorthPoint> NetWorth,
    CapitalStructure Structure,
    IReadOnlyList<BudgetVsActual> Budgets,
    IReadOnlyList<ForecastMonth> Forecast,
    double? RunwayMonths,
    bool UsesApproximateRates);

public sealed record MonthFlowItem(DateOnly Month, long IncomeMinor, long ExpenseMinor, long SavedMinor, double? SavingsRate);

public sealed record CategoryShare(long? CategoryId, string? Name, string? Icon, long AmountMinor, double Percent);

/// <param name="ByKind">"cash", "card", "deposit", "realestate", "vehicle", … with their totals; debts as "debt" with a negative total.</param>
/// <param name="ByCurrency">Money and assets by the currency they are in, converted.</param>
public sealed record CapitalStructure(IReadOnlyList<StructurePart> ByKind, IReadOnlyList<StructurePart> ByCurrency);

public sealed record StructurePart(string Key, long AmountMinor, double Percent);

public sealed record BudgetVsActual(long Id, string? Name, string? Icon, long LimitMinor, long SpentMinor, double Percent, string Period);

/// <param name="IncomeMinor">Regular income of the month plus the usual other income.</param>
/// <param name="ExpenseMinor">Regular payments of the month plus the usual other spending.</param>
/// <param name="ReservesMinor">What reserves ask to set aside.</param>
/// <param name="BalanceMinor">Money in accounts at the end of the month, if things go as usual.</param>
/// <param name="FreeMinor">The same minus what reserves hold back.</param>
public sealed record ForecastMonth(DateOnly Month, long IncomeMinor, long ExpenseMinor, long ReservesMinor, long BalanceMinor, long FreeMinor);
