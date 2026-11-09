using System.Net;
using System.Net.Http.Json;
using ExpensesBot.Api.Contracts.Profile;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests;

public class UsageStatsTests : IDisposable
{
    // A Monday, so the cohort weeks are easy to follow.
    private static readonly DateTime Now = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private async Task<User> UserAsync(long telegramId, DateTime createdAt)
    {
        var user = await _database.AddUserAsync(telegramId);
        await using var db = _database.CreateContext();
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAtUtc, createdAt));
        return user;
    }

    private static Transaction Entry(long userId, DateTime at, TransactionSource source) => new()
    {
        UserId = userId,
        AmountMinor = 100,
        Currency = "AMD",
        CreatedAtUtc = at,
        OccurredAtUtc = at,
        Source = source
    };

    [Fact]
    public async Task CountsPeopleByWhatTheyDid_NotByWhatRulesRecorded()
    {
        var appUser = await UserAsync(1, Now.AddDays(-20));
        var botUser = await UserAsync(2, Now.AddDays(-3));
        var idle = await UserAsync(3, Now.AddDays(-40));
        var old = await UserAsync(4, Now.AddDays(-60));

        await _database.AddAsync(
            new UserActivity { UserId = appUser.Id, Date = DateOnly.FromDateTime(Now), Channel = ActivityChannel.App },
            Entry(botUser.Id, Now.AddDays(-2), TransactionSource.Bot),
            Entry(idle.Id, Now.AddHours(-1), TransactionSource.Recurring),   // a rule, not the person
            Entry(old.Id, Now.AddDays(-25), TransactionSource.Unknown));     // before sources were tracked

        await using var db = _database.CreateContext();
        var report = await UsageStats.BuildAsync(db, Now, default);

        report.TotalUsers.Should().Be(4);
        report.NewUsers7.Should().Be(1);
        report.NewUsers30.Should().Be(2);
        report.ActiveToday.Should().Be(1);
        report.Active7.Should().Be(2);
        report.Active30.Should().Be(3, "the idle user's only entry came from a recurring rule");
        report.AppUsers30.Should().Be(1);
        report.BotUsers30.Should().Be(1);
        report.EntriesBySource30.Should().Contain("recurring", 1).And.Contain("bot", 1);
        report.Days.Should().HaveCount(UsageStats.ChartDays);
        report.Days[^1].ActiveUsers.Should().Be(1);
        report.Days[^3].BotUsers.Should().Be(1);
    }

    [Fact]
    public async Task Cohorts_ShowWhoCameBackInTheFollowingWeeks()
    {
        var weekStart = new DateTime(2026, 10, 26, 9, 0, 0, DateTimeKind.Utc); // Monday two weeks ago
        var returning = await UserAsync(1, weekStart);
        await UserAsync(2, weekStart.AddDays(1));

        await _database.AddAsync(Entry(returning.Id, weekStart.AddDays(8), TransactionSource.App));

        await using var db = _database.CreateContext();
        var cohort = (await UsageStats.BuildAsync(db, Now, default)).Cohorts
            .Single(c => c.WeekStart == DateOnly.FromDateTime(weekStart));

        cohort.Users.Should().Be(2);
        cohort.Retention.Should().Equal([0.5], "one of two came back the next week; the current week isn't over");
    }

    [Fact]
    public async Task Tracker_WritesADayOnce()
    {
        var user = await UserAsync(1, Now.AddDays(-1));
        var tracker = new ActivityTracker();

        await using (var db = _database.CreateContext())
        {
            await tracker.MarkAsync(db, user.Id, ActivityChannel.App, Now, default);
            await tracker.MarkAsync(db, user.Id, ActivityChannel.App, Now.AddHours(1), default);
            await tracker.MarkTelegramUserAsync(db, user.TelegramUserId, ActivityChannel.Bot, Now, default);
            await tracker.MarkTelegramUserAsync(db, 999, ActivityChannel.Bot, Now, default); // no account yet
            await new ActivityTracker().MarkAsync(db, user.Id, ActivityChannel.App, Now, default); // after a restart
            await tracker.MarkAsync(db, user.Id, ActivityChannel.App, Now.AddDays(1), default);
        }

        await using var check = _database.CreateContext();
        (await check.UserActivities.CountAsync()).Should().Be(3, "today in the app and the bot, and tomorrow in the app");
    }

    public void Dispose() => _database.Dispose();
}

public class AdminStatsEndpointTests
{
    private sealed class AdminFactory : CustomWebApplicationFactory
    {
        protected override IDictionary<string, string?> Settings =>
            new Dictionary<string, string?> { ["Telegram:AdminChatId"] = "900001" };
    }

    [Fact]
    public async Task OnlyTheDeveloperSeesTheStatistics_AndTheAppUseIsCounted()
    {
        await using var factory = new AdminFactory();
        var admin = factory.CreateClientForDevUser(900_001);
        var someone = factory.CreateClientForDevUser(900_002);

        (await someone.GetAsync("/api/v1/admin/stats")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await someone.GetFromJsonAsync<UserProfileResponse>("/api/v1/profile"))!.IsAdmin.Should().BeFalse();
        (await admin.GetFromJsonAsync<UserProfileResponse>("/api/v1/profile"))!.IsAdmin.Should().BeTrue();

        var report = await admin.GetFromJsonAsync<UsageReport>("/api/v1/admin/stats");
        report!.TotalUsers.Should().Be(2);
        report.AppUsers30.Should().Be(2, "both opened the app today");
    }
}
