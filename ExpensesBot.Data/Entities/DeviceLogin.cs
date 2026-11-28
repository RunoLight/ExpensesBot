namespace ExpensesBot.Data.Entities;

/// <summary>
/// An app on a phone asking to sign in. The app shows a link to the bot (t.me/bot?start=login_LINKCODE)
/// and a four-digit check code; the user confirms in the bot, where Telegram already knows who they are.
/// The app polls with a secret only it holds and, once confirmed, gets a device token. Lives ten minutes.
/// </summary>
public sealed class DeviceLogin
{
    public const int MaxDeviceNameLength = 40;

    public long Id { get; set; }

    /// <summary>Hex SHA-256 of the secret the app polls with; the link alone can't fetch the token.</summary>
    public string PollSecretHash { get; set; } = string.Empty;

    /// <summary>The code in the bot link.</summary>
    public string LinkCode { get; set; } = string.Empty;

    /// <summary>Four digits shown both in the app and in the bot, so the user sees it's their phone.</summary>
    public string CheckCode { get; set; } = string.Empty;

    /// <summary>"Pixel 8", as the phone calls itself.</summary>
    public string DeviceName { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>Who confirmed it in the bot; null while waiting.</summary>
    public long? UserId { get; set; }

    public bool Denied { get; set; }
}
