namespace ExpensesBot.Api.Contracts.Budgets;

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
    long? WalletId = null);

/// <param name="WalletId">A shared wallet's budget, counting every member's entries; null for personal.</param>
public sealed record CreateBudgetRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    DateTime StartDateUtc,
    DateTime EndDateUtc,
    long? WalletId = null);

public sealed record UpdateBudgetRequest(
    long AmountMinor,
    string Currency,
    long? CategoryId,
    DateTime StartDateUtc,
    DateTime EndDateUtc);
