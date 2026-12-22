using System.Globalization;
using System.Security.Cryptography;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Signing in to the Android app through the bot, the way a TV signs in with a phone: the app starts a
/// login and opens t.me/bot?start=login_CODE; the bot shows the device and the check code and asks the
/// user to confirm; the app, polling with its secret, then receives a device token (an
/// <see cref="ApiToken"/> with <see cref="ApiToken.IsDevice"/>) exactly once.
/// </summary>
public static class DeviceLogins
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The bot's start parameter: "/start login_CODE".</summary>
    public const string DeepLinkPrefix = "login_";

    /// <summary>Waiting logins at once, across everyone: a flood of starts can't fill the table.</summary>
    public const int MaxPending = 500;

    public sealed record Started(string PollSecret, string LinkCode, string CheckCode, DateTime ExpiresAtUtc);

    public enum PollState { Pending, Approved, Gone }

    public sealed record PollResult(PollState State, string? Token = null);

    /// <summary>A new login for the device; null when too many are waiting.</summary>
    public static async Task<Started?> StartAsync(ExpensesDbContext db, string? deviceName, DateTime now, CancellationToken ct)
    {
        await db.DeviceLogins.Where(x => x.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);
        if (await db.DeviceLogins.CountAsync(ct) >= MaxPending)
            return null;

        var name = (deviceName ?? "").Trim();
        if (name.Length == 0)
            name = "Android";
        if (name.Length > DeviceLogin.MaxDeviceNameLength)
            name = name[..DeviceLogin.MaxDeviceNameLength];

        var secret = AccessTokens.RandomUrlSafe(32);
        var login = new DeviceLogin
        {
            PollSecretHash = AccessTokens.Hash(secret),
            LinkCode = AccessTokens.RandomUrlSafe(12),
            CheckCode = RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4", CultureInfo.InvariantCulture),
            DeviceName = name,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + Lifetime
        };

        db.DeviceLogins.Add(login);
        await db.SaveChangesAsync(ct);
        return new Started(secret, login.LinkCode, login.CheckCode, login.ExpiresAtUtc);
    }

    /// <summary>The code from "/start login_CODE".</summary>
    public static bool TryReadLinkCode(string? text, out string code)
    {
        var parts = (text ?? "").Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        code = parts.Length == 2 && parts[1].StartsWith(DeepLinkPrefix, StringComparison.Ordinal)
            ? parts[1][DeepLinkPrefix.Length..]
            : string.Empty;
        return code.Length is > 0 and <= 24;
    }

    /// <summary>A login still waiting for the user's answer.</summary>
    public static Task<DeviceLogin?> FindWaitingAsync(ExpensesDbContext db, string linkCode, DateTime now, CancellationToken ct) =>
        db.DeviceLogins.FirstOrDefaultAsync(x => x.LinkCode == linkCode && x.ExpiresAtUtc > now && x.UserId == null && !x.Denied, ct);

    /// <summary>The user's answer in the bot. False when the login is gone or already answered.</summary>
    public static async Task<bool> AnswerAsync(ExpensesDbContext db, long loginId, long userId, bool approve, DateTime now, CancellationToken ct)
    {
        var login = await db.DeviceLogins.FirstOrDefaultAsync(x => x.Id == loginId && x.ExpiresAtUtc > now && x.UserId == null && !x.Denied, ct);
        if (login is null)
            return false;

        if (approve)
            login.UserId = userId;
        else
            login.Denied = true;

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// What the app learns when it asks: still waiting, the token (once — the login is then deleted),
    /// or gone (expired, refused, unknown secret).
    /// </summary>
    public static async Task<PollResult> PollAsync(ExpensesDbContext db, string? pollSecret, DateTime now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pollSecret) || pollSecret.Length > 100)
            return new PollResult(PollState.Gone);

        var hash = AccessTokens.Hash(pollSecret);
        var login = await db.DeviceLogins.FirstOrDefaultAsync(x => x.PollSecretHash == hash, ct);
        if (login is null || login.ExpiresAtUtc <= now || login.Denied)
        {
            if (login is not null)
            {
                db.DeviceLogins.Remove(login);
                await db.SaveChangesAsync(ct);
            }
            return new PollResult(PollState.Gone);
        }

        if (login.UserId is not { } userId)
            return new PollResult(PollState.Pending);

        var token = AccessTokens.New();
        db.ApiTokens.Add(new ApiToken
        {
            UserId = userId,
            Name = "📱 " + login.DeviceName,
            TokenHash = AccessTokens.Hash(token),
            Hint = token[..10],
            CreatedAtUtc = now,
            LastUsedAtUtc = now,
            IsDevice = true
        });
        db.DeviceLogins.Remove(login);
        await db.SaveChangesAsync(ct);

        return new PollResult(PollState.Approved, token);
    }
}
