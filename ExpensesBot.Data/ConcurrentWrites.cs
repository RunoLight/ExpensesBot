using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>What to do when another request or the Worker changed the row first (see <see cref="Entities.IVersioned"/>).</summary>
public static class ConcurrentWrites
{
    public const int MaxAttempts = 5;

    /// <summary>
    /// Runs a relative change ("100 less than whatever it is now") again from a fresh read when it loses.
    /// The operation must read everything it needs, save exactly once and do nothing after that save.
    /// Not for "pay the next one": there the winner may have done the very same thing.
    /// </summary>
    public static async Task<T> RetryAsync<T>(ExpensesDbContext db, Func<Task<T>> operation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts && db.Database.CurrentTransaction is null)
            {
                db.ChangeTracker.Clear();
            }
        }
    }
}
