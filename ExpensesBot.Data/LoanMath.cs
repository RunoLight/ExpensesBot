namespace ExpensesBot.Data;

/// <summary>
/// Annuity loans: the same payment every month, of which the interest on what is still owed
/// comes first and the rest pays the debt down. All amounts are in minor units.
/// </summary>
public static class LoanMath
{
    /// <summary>A schedule is never drawn longer than this (50 years).</summary>
    public const int MaxPayments = 600;

    public static decimal MonthlyRate(decimal annualRatePercent) => annualRatePercent / 100m / 12m;

    /// <summary>The payment that repays <paramref name="balance"/> in <paramref name="payments"/> months.</summary>
    public static long Payment(long balance, decimal annualRatePercent, int payments)
    {
        if (balance <= 0 || payments <= 0)
            return 0;

        var r = (double)MonthlyRate(annualRatePercent);
        if (r <= 0)
            return (balance + payments - 1) / payments;

        var payment = balance * r / (1 - Math.Pow(1 + r, -payments));
        return (long)Math.Ceiling(payment);
    }

    /// <summary>The interest of one month on <paramref name="balance"/>.</summary>
    public static long Interest(long balance, decimal annualRatePercent) =>
        balance <= 0 ? 0 : (long)Math.Round(balance * MonthlyRate(annualRatePercent), MidpointRounding.AwayFromZero);

    /// <summary>
    /// How many payments of <paramref name="payment"/> repay <paramref name="balance"/>;
    /// null when the payment doesn't even cover the interest.
    /// </summary>
    public static int? PaymentsLeft(long balance, decimal annualRatePercent, long payment)
    {
        if (balance <= 0)
            return 0;

        if (payment <= Interest(balance, annualRatePercent))
            return null;

        var count = 0;
        while (balance > 0 && count < MaxPayments)
        {
            balance -= payment - Interest(balance, annualRatePercent);
            count++;

            // Monthly rounding of the interest can leave a few minor units over: the last payment takes them.
            if (balance > 0 && balance <= RoundingSlack(count))
                balance = 0;
        }

        return balance > 0 ? null : count;
    }

    /// <summary>The debt left after <paramref name="paid"/> payments of <paramref name="payment"/>.</summary>
    public static long BalanceAfter(long principal, decimal annualRatePercent, long payment, int paid)
    {
        var balance = principal;
        for (var i = 0; i < paid && balance > 0; i++)
            balance -= Math.Min(balance, payment - Interest(balance, annualRatePercent));

        return Math.Max(0, balance);
    }

    /// <summary>What rounding the interest to whole minor units can leave over after so many payments.</summary>
    private static long RoundingSlack(int payments) => payments;

    /// <summary>One line of the repayment schedule.</summary>
    public readonly record struct Row(DateOnly Date, long Payment, long Interest, long Principal, long BalanceAfter);

    /// <summary>The payments that repay <paramref name="balance"/>, one a month from <paramref name="firstDate"/>.</summary>
    /// <param name="anchor">The date that fixes the day of the month (the loan's first payment).</param>
    public static List<Row> Schedule(long balance, decimal annualRatePercent, long payment, DateOnly anchor, DateOnly firstDate, int? limit = null)
    {
        var rows = new List<Row>();
        if (payment <= 0)
            return rows;

        var date = firstDate;
        while (balance > 0 && rows.Count < (limit ?? MaxPayments))
        {
            var interest = Interest(balance, annualRatePercent);
            if (payment <= interest)
                break;

            var principal = Math.Min(balance, payment - interest);
            if (balance - principal <= RoundingSlack(rows.Count + 1))
                principal = balance;
            balance -= principal;
            rows.Add(new Row(date, principal + interest, interest, principal, balance));
            date = PaymentSchedule.After(Entities.RecurrencePattern.Monthly, anchor, date);
        }

        return rows;
    }
}
