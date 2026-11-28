using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Tests;

public sealed class RecurringRunTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public RecurringRunTests()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.Migrate();
    }

    private ExpensesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(_connection).Options);

    private async Task<long> AddRuleAsync(DateOnly start, DateOnly next, int? max = null)
    {
        await using var db = CreateContext();
        var user = UserFactory.Create(1, "Test");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var rule = new RecurringTransaction
        {
            UserId = user.Id,
            AmountMinor = 1_000,
            Currency = "AMD",
            Pattern = RecurrencePattern.Monthly,
            StartDate = start,
            NextRunDate = next,
            MaxOccurrences = max,
            IsActive = true
        };
        db.RecurringTransactions.Add(rule);
        await db.SaveChangesAsync();
        return rule.Id;
    }

    [Fact]
    public async Task MissedPayments_AreCaughtUp_EachOnItsOwnDay()
    {
        var id = await AddRuleAsync(new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 15));

        await using var db = CreateContext();
        var created = await Worker.RecordDueRecurringAsync(db, Now, default);

        created.Should().Be(3);
        (await db.Transactions.Select(t => t.OccurredAtUtc).OrderBy(d => d).ToListAsync())
            .Select(d => d.Date).Should().Equal(new DateTime(2026, 9, 15), new DateTime(2026, 10, 15), new DateTime(2026, 11, 15));
        (await db.RecurringTransactions.SingleAsync(r => r.Id == id)).NextRunDate.Should().Be(new DateOnly(2026, 12, 15));
    }

    [Fact]
    public async Task TheLastPayment_EndsTheRule()
    {
        var id = await AddRuleAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), max: 2);

        await using var db = CreateContext();
        await db.RecurringTransactions.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.TimesExecuted, 1));

        (await Worker.RecordDueRecurringAsync(db, Now, default)).Should().Be(1);
        (await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.Id == id)).IsActive.Should().BeFalse();
        (await Worker.RecordDueRecurringAsync(db, Now.AddMonths(1), default)).Should().Be(0);
    }

    [Fact]
    public async Task NothingIsRecorded_BeforeTheDay()
    {
        await AddRuleAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1));

        await using var db = CreateContext();
        (await Worker.RecordDueRecurringAsync(db, Now, default)).Should().Be(0);
    }

    public void Dispose() => _connection.Dispose();
}

public sealed class NetWorthSnapshotTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public NetWorthSnapshotTests()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.Migrate();
    }

    private ExpensesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task EveryBookWithMoney_GetsOneSnapshotAMonth()
    {
        await using var db = CreateContext();
        var withMoney = UserFactory.Create(1, "A");
        var empty = UserFactory.Create(2, "B");
        db.Users.AddRange(withMoney, empty);
        await db.SaveChangesAsync();
        db.Accounts.Add(new Account { UserId = withMoney.Id, Name = "Cash", Currency = "AMD", OpeningBalanceMinor = 5_000_00 });
        await db.SaveChangesAsync();

        var now = new DateTime(2026, 11, 28, 17, 0, 0, DateTimeKind.Utc);
        (await Worker.RecordNetWorthAsync(db, now, default)).Should().Be(1);
        await Worker.RecordNetWorthAsync(db, now.AddHours(1), default);

        var snapshot = await db.NetWorthSnapshots.SingleAsync();
        snapshot.BookKey.Should().Be($"u:{withMoney.Id}");
        snapshot.Month.Should().Be(new DateOnly(2026, 11, 1));
        snapshot.AccountsMinor.Should().Be(5_000_00);
    }

    public void Dispose() => _connection.Dispose();
}

public class MiniAppLinksTests
{
    [Theory]
    [InlineData("https://runolight.github.io/ExpensesBot/", "https://runolight.github.io/ExpensesBot/?open=reconcile")]
    [InlineData("https://example.org/app?v=2", "https://example.org/app?v=2&open=reconcile")]
    public void Open_AddsTheScreenToTheAppsUrl(string url, string expected) =>
        MiniAppLinks.Open(url, MiniAppLinks.Reconcile).Should().Be(expected);
}
