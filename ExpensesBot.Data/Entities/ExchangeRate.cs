namespace ExpensesBot.Data.Entities;

/// <summary>
/// One currency pair on one day. Rows are never replaced by newer days, so a
/// transaction can be converted at the rate of the day it happened.
/// </summary>
public sealed class ExchangeRate
{
    public long Id { get; set; }

    /// <summary>The day the central bank set this rate for.</summary>
    public DateOnly Date { get; set; }

    public string FromCurrency { get; set; } = string.Empty;

    public string ToCurrency { get; set; } = string.Empty;

    public decimal Rate { get; set; }

    public DateTime FetchedAtUtc { get; set; } = DateTime.UtcNow;
}
