using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>
/// The first steps that make the app useful, in the order they pay off: record something, say
/// where the money is, plan what's regular, let the bank's messages record by themselves, see the
/// whole capital. A step is done when the data shows it, so there's nothing to tick by hand; the
/// app shows what's left until the user hides it, and the developer sees how far people get.
/// </summary>
public static class Onboarding
{
    public const string Entry = "entry";
    public const string Accounts = "accounts";
    public const string Plan = "plan";
    public const string Capture = "capture";
    public const string Capital = "capital";

    public static readonly IReadOnlyList<string> Steps = [Entry, Accounts, Plan, Capture, Capital];

    /// <summary>Which steps a user has done, in <see cref="Steps"/> order.</summary>
    public static async Task<IReadOnlyList<(string Step, bool Done)>> StepsAsync(ExpensesDbContext db, long userId, CancellationToken ct)
    {
        var done = new Dictionary<string, bool>
        {
            [Entry] = await db.Transactions.AnyAsync(t => t.UserId == userId && t.Source != TransactionSource.Recurring, ct),
            [Accounts] = await WalletBooks.VisibleAccounts(db, userId).AnyAsync(ct),
            [Plan] = await db.Budgets.AnyAsync(b => b.UserId == userId, ct) || await db.RecurringTransactions.AnyAsync(r => r.UserId == userId, ct),
            [Capture] = await db.ApiTokens.AnyAsync(t => t.UserId == userId, ct) ||
                        await db.Transactions.AnyAsync(t => t.UserId == userId && (t.Source == TransactionSource.BankMessage || t.Source == TransactionSource.Voice || t.Source == TransactionSource.Receipt), ct),
            [Capital] = await db.Assets.AnyAsync(a => a.UserId == userId, ct) || await db.Liabilities.AnyAsync(l => l.UserId == userId, ct)
        };

        return Steps.Select(s => (s, done[s])).ToList();
    }

    /// <summary>How many users have done each step (and, first, how many signed up); the demo's made-up users aren't counted.</summary>
    public static async Task<IReadOnlyList<(string Step, int Users)>> FunnelAsync(ExpensesDbContext db, CancellationToken ct)
    {
        var demo = db.Users.Where(u => u.TelegramUserId < 0).Select(u => u.Id);
        var users = await db.Users.CountAsync(u => u.TelegramUserId > 0, ct);
        var entry = await db.Transactions.Where(x => !demo.Contains(x.UserId)).Where(t => t.Source != TransactionSource.Recurring).Select(t => t.UserId).Distinct().CountAsync(ct);
        var accounts = await db.Accounts.Where(x => !demo.Contains(x.UserId)).Select(a => a.UserId).Distinct().CountAsync(ct);
        var plan = await db.Budgets.Where(x => !demo.Contains(x.UserId)).Select(b => b.UserId).Union(db.RecurringTransactions.Where(x => !demo.Contains(x.UserId)).Select(r => r.UserId)).Distinct().CountAsync(ct);
        var capture = await db.ApiTokens.Where(x => !demo.Contains(x.UserId)).Select(t => t.UserId)
            .Union(db.Transactions.Where(x => !demo.Contains(x.UserId)).Where(t => t.Source == TransactionSource.BankMessage || t.Source == TransactionSource.Voice || t.Source == TransactionSource.Receipt).Select(t => t.UserId))
            .Distinct().CountAsync(ct);
        var capital = await db.Assets.Where(x => !demo.Contains(x.UserId)).Select(a => a.UserId).Union(db.Liabilities.Where(x => !demo.Contains(x.UserId)).Select(l => l.UserId)).Distinct().CountAsync(ct);

        return [("signup", users), (Entry, entry), (Accounts, accounts), (Plan, plan), (Capture, capture), (Capital, capital)];
    }
}
