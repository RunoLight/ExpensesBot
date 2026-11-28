namespace ExpensesBot.Data.Entities;

/// <summary>
/// A personal access token: lets a program act as the user without Telegram — an MCP
/// client (Claude, an IDE), a script, a phone shortcut. Only its SHA-256 hash is stored;
/// the token itself is shown once, when it is made.
/// </summary>
public sealed class ApiToken
{
    public const int MaxNameLength = 60;

    /// <summary>Every token starts with it, so a leaked one is easy to recognise.</summary>
    public const string Prefix = "eb_";

    public long Id { get; set; }

    public long UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>What it is for ("Claude Desktop").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Hex SHA-256 of the token.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>The first characters of the token, to tell tokens apart in the list.</summary>
    public string Hint { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>The day it was last used (updated at most once a day).</summary>
    public DateTime? LastUsedAtUtc { get; set; }

    /// <summary>
    /// Made by signing in from the Android app (<see cref="DeviceLogin"/>): it acts as the app itself,
    /// with everything the Mini App may do, rather than as a program limited to reading and recording.
    /// </summary>
    public bool IsDevice { get; set; }
}
