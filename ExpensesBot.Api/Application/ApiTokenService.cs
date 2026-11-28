using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Tokens;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Application;

/// <summary>
/// Personal access tokens for programs acting as the user: MCP clients, scripts, shortcuts.
/// A token is 32 random bytes; only its SHA-256 is stored, so the database never holds a
/// usable token. Tokens are made and revoked only from the Mini App, never with a token.
/// Signing in on the Android app makes a device token too (see <see cref="DeviceLogins"/>); it is listed here,
/// and revoking it signs the phone out.
/// </summary>
public sealed class ApiTokenService(ExpensesDbContext db, TimeProvider clock)
{
    public const int MaxTokens = 10;

    public Task<List<ApiTokenResponse>> GetAllAsync(long userId, CancellationToken ct) =>
        db.ApiTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new ApiTokenResponse(t.Id, t.Name, t.Hint, t.CreatedAtUtc, t.LastUsedAtUtc, t.IsDevice))
            .ToListAsync(ct);

    public async Task<Result<CreatedApiTokenResponse>> CreateAsync(long userId, CreateApiTokenRequest request, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > ApiToken.MaxNameLength)
            return Error.Validation(t => t.NameLength(ApiToken.MaxNameLength));

        if (await db.ApiTokens.CountAsync(t => t.UserId == userId, ct) >= MaxTokens)
            return Error.Conflict(t => t.TooManyTokens(MaxTokens));

        var token = AccessTokens.New();

        var entity = new ApiToken
        {
            UserId = userId,
            Name = name,
            TokenHash = AccessTokens.Hash(token),
            Hint = token[..10],
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        db.ApiTokens.Add(entity);
        await db.SaveChangesAsync(ct);

        return new CreatedApiTokenResponse(
            new ApiTokenResponse(entity.Id, entity.Name, entity.Hint, entity.CreatedAtUtc, null), token);
    }

    public async Task<Result> DeleteAsync(long userId, long id, CancellationToken ct) =>
        await db.ApiTokens.Where(t => t.Id == id && t.UserId == userId).ExecuteDeleteAsync(ct) == 0
            ? Error.NotFound()
            : Result.Success();

    /// <summary>The token (with its user), or null for an unknown one. Marks the token used (once a day).</summary>
    public async Task<ApiToken?> FindAsync(string token, CancellationToken ct)
    {
        if (!token.StartsWith(ApiToken.Prefix, StringComparison.Ordinal) || token.Length > 100)
            return null;

        var hash = AccessTokens.Hash(token);
        var match = await db.ApiTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (match is null)
            return null;

        var now = clock.GetUtcNow().UtcDateTime;
        if (match.LastUsedAtUtc is null || match.LastUsedAtUtc.Value.Date < now.Date)
        {
            match.LastUsedAtUtc = now;
            await db.SaveChangesAsync(ct);
        }

        return match;
    }
}
