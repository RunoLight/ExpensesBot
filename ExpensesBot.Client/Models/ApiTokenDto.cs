namespace ExpensesBot.Client.Models;

/// <summary>A personal access token for MCP clients and scripts; the token itself is only shown once.</summary>
public sealed record ApiTokenDto(long Id, string Name, string Hint, DateTime CreatedAtUtc, DateTime? LastUsedAtUtc);

public sealed record CreatedApiTokenDto(ApiTokenDto Info, string Token);
