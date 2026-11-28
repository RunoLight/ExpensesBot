namespace ExpensesBot.Client.Models;

/// <param name="StartDateUtc">The counted window: the budget's own dates, or this month for a monthly one.</param>
/// <param name="Period">"custom" or "monthly".</param>
/// <param name="FirstDateUtc">The day a monthly budget started on.</param>
/// <param name="LastDateUtc">The day a monthly budget stops; null when it repeats until deleted.</param>
public sealed record BudgetDto(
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
    DateTime? LastDateUtc = null)
{
    public bool IsMonthly => Period == "monthly";
}
