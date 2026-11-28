namespace ExpensesBot.Api.Contracts.Tokens;

/// <param name="Hint">The token's first characters, to tell it apart.</param>
/// <param name="IsDevice">Made by signing in on the Android app; revoking it signs the phone out.</param>
public sealed record ApiTokenResponse(long Id, string Name, string Hint, DateTime CreatedAtUtc, DateTime? LastUsedAtUtc, bool IsDevice = false);

public sealed record CreateApiTokenRequest(string? Name);

/// <param name="Token">The token itself: shown this once, only its hash is kept.</param>
public sealed record CreatedApiTokenResponse(ApiTokenResponse Info, string Token);
