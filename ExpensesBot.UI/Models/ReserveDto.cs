namespace ExpensesBot.UI.Models;

/// <param name="Kind">"payment" or "replacement".</param>
/// <param name="MonthlyNow">What to set aside this month to be ready by the due date.</param>
/// <param name="Status">"funded", "on-track", "behind" or "due".</param>
public sealed record ReserveDto(
    long Id,
    string Name,
    string Kind,
    long AmountMinor,
    string Currency,
    int IntervalMonths,
    DateOnly NextDueDate,
    long SavedMinor,
    long MonthlyEven,
    long MonthlyNow,
    int MonthsLeft,
    int DaysLeft,
    string Status,
    long? CategoryId,
    string? CategoryName,
    string? CategoryIcon,
    long? AccountId,
    string? AccountName,
    long? WalletId,
    long MonthlyNowInDisplay)
{
    public bool IsReplacement => Kind == "replacement";

    public double Percent => AmountMinor <= 0 ? 0 : Math.Min(100, SavedMinor * 100.0 / AmountMinor);
}

public sealed record ReservesDto(List<ReserveDto> Items, long MonthlyTotal, string Currency)
{
    public static ReservesDto Empty(string currency) => new([], 0, currency);
}

public sealed record ReserveSetAside(long ReserveId, long AmountMinor, long? FromAccountId);

public sealed record ReservePayment(long ReserveId, long? AmountMinor);
