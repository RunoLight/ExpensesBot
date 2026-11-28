namespace ExpensesBot.UI.Models;

/// <summary>A personal access token for MCP clients and scripts; the token itself is only shown once.</summary>
/// <param name="IsDevice">The Android app signed in with it; revoking it signs the phone out.</param>
public sealed record ApiTokenDto(long Id, string Name, string Hint, DateTime CreatedAtUtc, DateTime? LastUsedAtUtc, bool IsDevice = false);

public sealed record CreatedApiTokenDto(ApiTokenDto Info, string Token);
