namespace ExpensesBot.UI.Models;

/// <summary>A sign-in started by the Android app; the user confirms it in the bot.</summary>
public sealed record DeviceLoginStartedDto(string PollSecret, string LinkCode, string CheckCode, DateTime ExpiresAtUtc);

/// <param name="Status">"pending", "approved" (with the token) or "gone".</param>
public sealed record DeviceLoginPollDto(string Status, string? Token);

/// <summary>What the API did with a bank notification or a receipt.</summary>
/// <param name="Status">"created", "duplicate" or "not_understood".</param>
public sealed record CaptureDto(string Status, TransactionDto? Transaction, long? DuplicateOfId);
