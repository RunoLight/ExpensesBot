namespace ExpensesBot.Api.Contracts.Budgets;

/// <param name="StartDateUtc">Where the counted window starts: the budget's start, or for a monthly one this month's 1st.</param>
/// <param name="EndDateUtc">Where the counted window ends.</param>
/// <param name="Period">"custom" (its own dates) or "monthly" (every calendar month).</param>
/// <param name="FirstDateUtc">The day a monthly budget started on.</param>
/// <param name="LastDateUtc">The day a monthly budget stops; null when it repeats until deleted.</param>
public sealed record BudgetResponse(
    long Id,
    long AmountMinor,
    string Currency,
    long? CategoryId,
    string? CategoryName,
    string? CategoryIcon,
    DateTime StartDateUtc,
    DateTime EndDateUtc,
    bool IsActive,
    long SpentAmountMinor,
    double ProgressPercent,
    long? WalletId = null,
    string Period = "custom",
    DateTime? FirstDateUtc = null,
    DateTime? LastDateUtc = null);

/// <param name="WalletId">A shared wallet's budget, counting every member's entries; null for personal.</param>
/// <param name="Period">"monthly" repeats every month from the start date (the end date is optional then); "custom" by default.</param>
public sealed record CreateBudgetRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    DateTime StartDateUtc,
    DateTime? EndDateUtc,
    long? WalletId = null,
    string? Period = null);

public sealed record UpdateBudgetRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    DateTime StartDateUtc,
    DateTime? EndDateUtc,
    string? Period = null);
