namespace ExpensesBot.Data.Entities;

/// <summary>
/// A pressed bot button that has already moved money. Telegram delivers an update again when the Worker
/// stops before confirming it; the row is saved together with what the button did, so the second delivery
/// finds it and does nothing.
/// </summary>
public sealed class ProcessedCallback
{
    public const int MaxIdLength = 64;

    /// <summary>Telegram keeps undelivered updates for a day; two leave a margin.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(2);

    /// <summary>Telegram's callback_query id: one per press.</summary>
    public string Id { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}
