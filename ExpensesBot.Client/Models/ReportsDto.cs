namespace ExpensesBot.Client.Models;

/// <summary>Reports of one book: months, averages, net worth, budgets and the forecast.</summary>
public sealed record ReportsDto(
    string Currency,
    List<MonthFlowDto> Months,
    long AverageIncomeMinor,
    long AverageExpenseMinor,
    double? SavingsRate,
    List<CategoryShareDto> TopCategories,
    List<NetWorthPointDto> NetWorth,
    CapitalStructureDto Structure,
    List<BudgetVsActualDto> Budgets,
    List<ForecastMonthDto> Forecast,
    double? RunwayMonths,
    bool UsesApproximateRates);

public sealed record MonthFlowDto(DateOnly Month, long IncomeMinor, long ExpenseMinor, long SavedMinor, double? SavingsRate);

public sealed record CategoryShareDto(long? CategoryId, string? Name, string? Icon, long AmountMinor, double Percent);

public sealed record CapitalStructureDto(List<StructurePartDto> ByKind, List<StructurePartDto> ByCurrency);

public sealed record StructurePartDto(string Key, long AmountMinor, double Percent);

public sealed record BudgetVsActualDto(long Id, string? Name, string? Icon, long LimitMinor, long SpentMinor, double Percent, string Period);

public sealed record ForecastMonthDto(DateOnly Month, long IncomeMinor, long ExpenseMinor, long ReservesMinor, long BalanceMinor, long FreeMinor);
