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
