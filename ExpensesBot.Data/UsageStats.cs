using ExpensesBot.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Data;

/// <summary>One day of the usage chart.</summary>
/// <param name="ActiveUsers">Did anything that day, in the app or the bot.</param>
/// <param name="Entries">Transactions created that day, by anyone and any source, recurring ones included.</param>
public sealed record UsageDay(DateOnly Date, int ActiveUsers, int AppUsers, int BotUsers, int NewUsers, int Entries);

/// <summary>Users who signed up in one week, and the share of them active in each following week.</summary>
/// <param name="Retention">Week 1 is the week after sign-up; only weeks that have fully passed are listed.</param>
public sealed record UsageCohort(DateOnly WeekStart, int Users, IReadOnlyList<double> Retention);

/// <summary>Aggregate usage numbers for the developer: counts only, nothing anyone wrote.</summary>
public sealed record UsageReport(
    DateTime GeneratedAtUtc,
    int TotalUsers,
    int NewUsers7,
    int NewUsers30,
    int ActiveToday,
    int Active7,
    int Active30,
    int AppUsers30,
    int BotUsers30,
    int EntriesTotal,
    int Entries30,
    IReadOnlyDictionary<string, int> EntriesBySource30,
    IReadOnlyList<UsageDay> Days,
    IReadOnlyList<UsageCohort> Cohorts,
    IReadOnlyDictionary<string, int> FeatureUsers,
    int Wallets,
    int SharedWallets,
    int ActiveFamilies7,
    IReadOnlyDictionary<string, int> Languages,
    IReadOnlyDictionary<string, int> DisplayCurrencies,
    int Feedback30,
    IReadOnlyList<UsageFunnelStep> Funnel);

/// <summary>How many users got as far as a first step: "signup", "entry", "accounts", "plan", "capture", "capital".</summary>
public sealed record UsageFunnelStep(string Step, int Users);

/// <summary>
/// Counts users and how actively they use the app. A user is active on a day
/// when they opened the Mini App or wrote to the bot (<see cref="UserActivity"/>),
/// or recorded something themselves — which also covers the time before
/// activity was tracked. Entries made by recurring rules don't count as activity.
/// </summary>
public static class UsageStats
{
    public const int ChartDays = 30;
    public const int CohortWeeks = 8;

    public static async Task<UsageReport> BuildAsync(ExpensesDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(nowUtc);
        var since = today.AddDays(-(CohortWeeks + 1) * 7);
        var sinceUtc = since.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        // The public demo's made-up users (negative ids) aren't anyone.
        var demo = db.Users.Where(u => u.TelegramUserId < 0).Select(u => u.Id);

        var users = await db.Users.AsNoTracking()
            .Where(u => u.TelegramUserId > 0)
            .Select(u => new { u.Id, u.CreatedAtUtc, u.Language, u.DisplayCurrency })
            .ToListAsync(ct);

        var tracked = await db.UserActivities.Where(x => !demo.Contains(x.UserId)).AsNoTracking()
            .Where(a => a.Date >= since)
            .Select(a => new { a.UserId, a.Date, a.Channel })
            .ToListAsync(ct);

        var recorded = await db.Transactions.Where(x => !demo.Contains(x.UserId)).AsNoTracking()
            .Where(t => t.CreatedAtUtc >= sinceUtc)
            .Select(t => new { t.UserId, t.CreatedAtUtc, t.Source })
            .ToListAsync(ct);

        // (user, day, channel or null when unknown) for everything a person did.
        var activity = tracked
            .Select(a => (a.UserId, a.Date, Channel: (ActivityChannel?)a.Channel))
            .Concat(recorded
                .Where(t => t.Source != TransactionSource.Recurring)
                .Select(t => (t.UserId, Date: DateOnly.FromDateTime(t.CreatedAtUtc), Channel: t.Source switch
                {
                    TransactionSource.Bot => (ActivityChannel?)ActivityChannel.Bot,
                    TransactionSource.App or TransactionSource.Import => ActivityChannel.App,
                    _ => null
                })))
            .Distinct()
            .ToList();

        int ActiveSince(int days, ActivityChannel? channel = null) =>
            activity.Where(a => a.Date > today.AddDays(-days) && (channel is null || a.Channel == channel))
                .Select(a => a.UserId).Distinct().Count();

        var days = Enumerable.Range(0, ChartDays)
            .Select(i => today.AddDays(i - ChartDays + 1))
            .Select(day =>
            {
                var onDay = activity.Where(a => a.Date == day).ToList();
                return new UsageDay(
                    day,
                    onDay.Select(a => a.UserId).Distinct().Count(),
                    onDay.Where(a => a.Channel == ActivityChannel.App).Select(a => a.UserId).Distinct().Count(),
                    onDay.Where(a => a.Channel == ActivityChannel.Bot).Select(a => a.UserId).Distinct().Count(),
                    users.Count(u => DateOnly.FromDateTime(u.CreatedAtUtc) == day),
                    recorded.Count(t => DateOnly.FromDateTime(t.CreatedAtUtc) == day));
            })
            .ToList();

        // Weekly cohorts, weeks starting on Monday.
        var thisWeek = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var activeWeeks = activity
            .Select(a => (a.UserId, Week: a.Date.AddDays(-(((int)a.Date.DayOfWeek + 6) % 7))))
            .ToHashSet();

        var cohorts = Enumerable.Range(1, CohortWeeks)
            .Select(back => thisWeek.AddDays(-7 * back))
            .Select(week =>
            {
                var members = users
                    .Where(u => DateOnly.FromDateTime(u.CreatedAtUtc) >= week && DateOnly.FromDateTime(u.CreatedAtUtc) < week.AddDays(7))
                    .Select(u => u.Id)
                    .ToList();

                var passed = (thisWeek.DayNumber - week.DayNumber) / 7 - 1;
                var retention = Enumerable.Range(1, Math.Max(passed, 0))
                    .Select(k => members.Count == 0
                        ? 0d
                        : (double)members.Count(id => activeWeeks.Contains((id, week.AddDays(7 * k)))) / members.Count)
                    .ToList();

                return new UsageCohort(week, members.Count, retention);
            })
            .ToList();

        var monthAgo = nowUtc.AddDays(-30);
        var weekAgo = nowUtc.AddDays(-7);

        var features = new Dictionary<string, int>
        {
            ["wallets"] = await db.WalletMembers.Select(m => m.UserId).Distinct().CountAsync(ct),
            ["accounts"] = await db.Accounts.Where(x => !demo.Contains(x.UserId)).Select(a => a.UserId).Distinct().CountAsync(ct),
            ["budgets"] = await db.Budgets.Where(x => !demo.Contains(x.UserId)).Select(b => b.UserId).Distinct().CountAsync(ct),
            ["goals"] = await db.Goals.Where(x => !demo.Contains(x.UserId)).Select(g => g.UserId).Distinct().CountAsync(ct),
            ["reserves"] = await db.Reserves.Where(x => !demo.Contains(x.UserId)).Select(r => r.UserId).Distinct().CountAsync(ct),
            ["recurring"] = await db.RecurringTransactions.Where(x => !demo.Contains(x.UserId)).Select(r => r.UserId).Distinct().CountAsync(ct),
            ["tags"] = await db.Tags.Where(x => !demo.Contains(x.UserId)).Select(t => t.UserId).Distinct().CountAsync(ct),
            ["10+ entries"] = await db.Transactions.Where(x => !demo.Contains(x.UserId)).GroupBy(t => t.UserId).CountAsync(g => g.Count() >= 10, ct)
        };

        var bySource = recorded
            .Where(t => t.CreatedAtUtc >= monthAgo)
            .GroupBy(t => t.Source.ToString().ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Count());

        var walletSizes = await db.Wallets.Select(w => w.Members.Count).ToListAsync(ct);

        var activeFamilies = await db.Transactions
            .Where(t => t.WalletId != null && t.CreatedAtUtc >= weekAgo && t.Source != TransactionSource.Recurring)
            .GroupBy(t => t.WalletId)
            .CountAsync(g => g.Select(t => t.UserId).Distinct().Count() >= 2, ct);

        return new UsageReport(
            nowUtc,
            users.Count,
            users.Count(u => u.CreatedAtUtc >= weekAgo),
            users.Count(u => u.CreatedAtUtc >= monthAgo),
            ActiveSince(1),
            ActiveSince(7),
            ActiveSince(30),
            ActiveSince(30, ActivityChannel.App),
            ActiveSince(30, ActivityChannel.Bot),
            await db.Transactions.Where(x => !demo.Contains(x.UserId)).CountAsync(ct),
            recorded.Count(t => t.CreatedAtUtc >= monthAgo),
            bySource,
            days,
            cohorts,
            features,
            walletSizes.Count,
            walletSizes.Count(n => n >= 2),
            activeFamilies,
            users.GroupBy(u => u.Language).ToDictionary(g => g.Key, g => g.Count()),
            users.GroupBy(u => u.DisplayCurrency).ToDictionary(g => g.Key, g => g.Count()),
            await db.Feedback.CountAsync(f => f.CreatedAtUtc >= monthAgo, ct),
            (await Onboarding.FunnelAsync(db, ct)).Select(s => new UsageFunnelStep(s.Step, s.Users)).ToList());
    }
}
