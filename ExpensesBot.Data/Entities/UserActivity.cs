namespace ExpensesBot.Data.Entities;

/// <summary>Where a user was active.</summary>
public enum ActivityChannel
{
    /// <summary>The Mini App (any authenticated API request).</summary>
    App = 1,

    /// <summary>A message or a button in the bot's chat.</summary>
    Bot = 2
}

/// <summary>
/// One user active on one day through one channel — no more than that: usage
/// statistics need counts of active people, not what they did.
/// </summary>
public sealed class UserActivity
{
    public long UserId { get; set; }

    public User User { get; set; } = null!;

    public DateOnly Date { get; set; }

    public ActivityChannel Channel { get; set; }
}

/// <summary>How a transaction came to be, for usage statistics.</summary>
public enum TransactionSource
{
    /// <summary>Recorded before sources were tracked.</summary>
    Unknown = 0,
    App = 1,
    Bot = 2,
    Recurring = 3,
    Import = 4,

    /// <summary>Read from a bank's SMS or push (forwarded to the bot or sent by a phone automation).</summary>
    BankMessage = 5,

    /// <summary>Spoken to the bot as a voice message.</summary>
    Voice = 6,

    /// <summary>Read from a photo of a receipt sent to the bot.</summary>
    Receipt = 7
}
