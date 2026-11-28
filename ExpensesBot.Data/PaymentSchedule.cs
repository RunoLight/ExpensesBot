using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>
/// The dates a recurring rule records on. Every date is counted from the rule's first
/// date, so a payment on the 31st lands on the last day of a short month and comes back
/// to the 31st in the next long one, instead of drifting to the 28th for good.
/// </summary>
public static class PaymentSchedule
{
    /// <summary>The longest a rule can run: 50 years of monthly payments.</summary>
    public const int MaxOccurrences = 600;

    /// <summary>The longest gap between payments: every 99 periods.</summary>
    public const int MaxInterval = 99;

    /// <summary>The <paramref name="index"/>-th date (0 is the first one) of a rule recording every <paramref name="every"/> periods.</summary>
    public static DateOnly Occurrence(RecurrencePattern pattern, DateOnly start, int index, int every) =>
        Occurrence(pattern, start, index * Math.Max(1, every));

    /// <summary>How many payments of a rule recording every <paramref name="every"/> periods lie between the first date and <paramref name="date"/>.</summary>
    public static int IndexOf(RecurrencePattern pattern, DateOnly start, DateOnly date, int every) =>
        IndexOf(pattern, start, date) / Math.Max(1, every);

    /// <summary>The <paramref name="index"/>-th date (0 is the first one).</summary>
    public static DateOnly Occurrence(RecurrencePattern pattern, DateOnly start, int index) => pattern switch
    {
        RecurrencePattern.Daily => start.AddDays(index),
        RecurrencePattern.Weekly => start.AddDays(7 * index),
        RecurrencePattern.Yearly => start.AddYears(index),
        _ => start.AddMonths(index)
    };

    /// <summary>How many periods lie between the first date and <paramref name="date"/> (rounded down, never negative).</summary>
    public static int IndexOf(RecurrencePattern pattern, DateOnly start, DateOnly date)
    {
        if (date <= start)
            return 0;

        var index = pattern switch
        {
            RecurrencePattern.Daily => date.DayNumber - start.DayNumber,
            RecurrencePattern.Weekly => (date.DayNumber - start.DayNumber) / 7,
            RecurrencePattern.Yearly => date.Year - start.Year,
            _ => (date.Year - start.Year) * 12 + date.Month - start.Month
        };

        // A month (or year) counted whole although its date isn't reached yet.
        while (index > 0 && Occurrence(pattern, start, index) > date)
            index--;

        return index;
    }

    /// <summary>The first date on or after <paramref name="from"/>.</summary>
    public static DateOnly FirstOnOrAfter(RecurrencePattern pattern, DateOnly start, DateOnly from, int every = 1)
    {
        var index = IndexOf(pattern, start, from, every);
        var date = Occurrence(pattern, start, index, every);
        return date >= from ? date : Occurrence(pattern, start, index + 1, every);
    }

    /// <summary>The date after <paramref name="current"/>.</summary>
    public static DateOnly After(RecurrencePattern pattern, DateOnly start, DateOnly current, int every = 1) =>
        Occurrence(pattern, start, IndexOf(pattern, start, current, every) + 1, every);

    /// <summary>
    /// The last date of a rule that ends after a number of payments and/or on a date;
    /// null when it runs until stopped.
    /// </summary>
    public static DateOnly? LastDate(RecurrencePattern pattern, DateOnly start, int? maxOccurrences, DateOnly? endDate, int every = 1)
    {
        DateOnly? byCount = maxOccurrences is > 0 ? Occurrence(pattern, start, maxOccurrences.Value - 1, every) : null;
        DateOnly? byDate = endDate is { } end && end >= start ? Occurrence(pattern, start, IndexOf(pattern, start, end, every), every) : null;

        return (byCount, byDate) switch
        {
            ({ } c, { } d) => c < d ? c : d,
            ({ } c, null) => c,
            (null, { } d) => d,
            _ => endDate is { } past && past < start ? past : null
        };
    }

    /// <summary>
    /// Payments still to come, counting <paramref name="next"/>; null when the rule has no end.
    /// </summary>
    public static int? Remaining(RecurrencePattern pattern, DateOnly start, DateOnly next, int? maxOccurrences, DateOnly? endDate, int every = 1)
    {
        if (LastDate(pattern, start, maxOccurrences, endDate, every) is not { } last)
            return null;

        if (next > last)
            return 0;

        return IndexOf(pattern, start, last, every) - IndexOf(pattern, start, next, every) + 1;
    }

    /// <summary>Whether the rule has nothing more to record.</summary>
    public static bool HasEnded(RecurringTransaction rule) =>
        LastDate(rule.Pattern, rule.StartDate, rule.MaxOccurrences, rule.EndDate, rule.Interval) is { } last && rule.NextRunDate > last;


    /// <summary>
    /// The dates a rule records on from <paramref name="from"/> to <paramref name="to"/> inclusive,
    /// starting at its next date and stopping where it ends.
    /// </summary>
    public static IEnumerable<DateOnly> Dates(RecurringTransaction rule, DateOnly from, DateOnly to)
    {
        if (!rule.IsActive)
            yield break;

        var last = LastDate(rule.Pattern, rule.StartDate, rule.MaxOccurrences, rule.EndDate, rule.Interval);
        var date = rule.NextRunDate < from ? FirstOnOrAfter(rule.Pattern, rule.StartDate, from, rule.Interval) : rule.NextRunDate;

        while (date <= to && (last is null || date <= last.Value))
        {
            yield return date;
            date = After(rule.Pattern, rule.StartDate, date, rule.Interval);
        }
    }
}
