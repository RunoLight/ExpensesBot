using System.Collections.Concurrent;
using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// Notes that a user was active today through a channel. Only the first time a
/// day reaches the database: the process remembers what it has already written,
/// so a busy Mini App session costs one insert, not one per request. A process
/// restart at worst repeats an insert, which the primary key ignores.
/// </summary>
public sealed class ActivityTracker
{
    private readonly ConcurrentDictionary<(long Key, ActivityChannel Channel), byte> _seen = new();
    private DateOnly _day;

    /// <summary>For a user known by their id (the API, after authentication).</summary>
    public Task MarkAsync(ExpensesDbContext db, long userId, ActivityChannel channel, DateTime nowUtc, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(nowUtc);
        return FirstToday(userId, channel, today)
            ? InsertAsync(db, userId, channel, today, ct)
            : Task.CompletedTask;
    }

    /// <summary>For someone writing to the bot; nothing is recorded until they have an account.</summary>
    public async Task MarkTelegramUserAsync(
        ExpensesDbContext db, long telegramUserId, ActivityChannel channel, DateTime nowUtc, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(nowUtc);

        // Telegram ids and internal ids could collide: keep them apart in the cache.
        if (!FirstToday(-telegramUserId, channel, today))
            return;

        var userId = await db.Users
            .Where(u => u.TelegramUserId == telegramUserId)
            .Select(u => (long?)u.Id)
            .FirstOrDefaultAsync(ct);

        if (userId is { } id)
            await InsertAsync(db, id, channel, today, ct);
        else
            _seen.TryRemove((-telegramUserId, channel), out _); // try again once the account exists
    }

    private bool FirstToday(long key, ActivityChannel channel, DateOnly today)
    {
        lock (_seen)
        {
            if (_day != today)
            {
                _seen.Clear();
                _day = today;
            }
        }

        return _seen.TryAdd((key, channel), 0);
    }

    // ON CONFLICT DO NOTHING works in SQLite and PostgreSQL alike; the quotes keep the names'
    // case on PostgreSQL, which folds bare identifiers to lower case.
    private static Task InsertAsync(ExpensesDbContext db, long userId, ActivityChannel channel, DateOnly day, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"UserActivities\" (\"UserId\", \"Date\", \"Channel\") VALUES ({userId}, {day}, {(int)channel}) ON CONFLICT DO NOTHING",
            ct);
}
