using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>
/// How much to set aside for a reserve. The even share is the payment spread over its
/// interval (120 000 a year is 10 000 a month); what to set aside this month spreads
/// what is still missing over the months left, so a late start or a skipped month is
/// caught up before the due date.
/// </summary>
/// <param name="MonthsLeft">Months to set aside in, counting this one; at least 1.</param>
/// <param name="MonthlyEven">The payment divided by its interval.</param>
/// <param name="MonthlyNow">What to set aside this month to have the payment ready.</param>
/// <param name="ExpectedSaved">What an even plan would have set aside by now.</param>
/// <param name="DaysLeft">Days until the due date; negative when it has passed.</param>
public sealed record ReservePlan(
    int MonthsLeft,
    long MonthlyEven,
    long MonthlyNow,
    long ExpectedSaved,
    int DaysLeft)
{
    /// <summary>Remind this many days before the due date.</summary>
    public const int ReminderDays = 30;

    public bool IsFunded(long savedMinor, long amountMinor) => savedMinor >= amountMinor;

    public bool IsBehind(long savedMinor) => savedMinor < ExpectedSaved;

    public static ReservePlan For(Reserve reserve, DateOnly today) =>
        For(reserve.AmountMinor, reserve.SavedMinor, reserve.IntervalMonths, reserve.NextDueDate, today);

    public static ReservePlan For(long amountMinor, long savedMinor, int intervalMonths, DateOnly nextDue, DateOnly today)
    {
        var interval = Math.Max(1, intervalMonths);

        // Whole months from this one to the due one: due next month leaves this month only,
        // due this month (or overdue) still gets this month.
        var monthsLeft = Math.Max(1, (nextDue.Year - today.Year) * 12 + nextDue.Month - today.Month);

        var missing = Math.Max(0, amountMinor - savedMinor);
        var monthlyNow = CeilDiv(missing, monthsLeft);
        var monthlyEven = CeilDiv(amountMinor, interval);

        // Months already passed in the current interval; the even plan has set aside that many shares.
        var passed = Math.Clamp(interval - monthsLeft, 0, interval);
        var expected = amountMinor * passed / interval;

        return new ReservePlan(monthsLeft, monthlyEven, monthlyNow, expected, nextDue.DayNumber - today.DayNumber);
    }

    /// <summary>The due date after a payment: one interval later, keeping the day where the month has it.</summary>
    public static DateOnly NextAfter(DateOnly due, int intervalMonths) => due.AddMonths(Math.Max(1, intervalMonths));

    private static long CeilDiv(long value, long divisor) => value <= 0 ? 0 : (value + divisor - 1) / divisor;
}
