using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Tests;

/// <summary>The demo household: built once a day, the same within it, and kept out of the statistics.</summary>
public sealed class DemoDataTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 15, 0, 0, DateTimeKind.Utc);
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public DemoDataTests() => connection.Open();

    public void Dispose() => connection.Dispose();

    private ExpensesDbContext Db()
    {
        var db = new ExpensesDbContext(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(connection).Options);
        db.Database.Migrate();
        return db;
    }

    [Fact]
    public async Task IsBuiltOnceADay_AndLeftOutOfTheStatistics()
    {
        await using var db = Db();

        var first = await DemoData.EnsureAsync(db, "ru", Now, default);
        var again = await DemoData.EnsureAsync(db, "ru", Now.AddHours(3), default);
        again.Id.Should().Be(first.Id);
        var entries = await db.Transactions.CountAsync(t => t.UserId == first.Id);
        entries.Should().BeGreaterThan(100);
        (await db.Accounts.CountAsync(a => a.UserId == first.Id)).Should().Be(4);

        // The family wallet: two members, entries from both, split on.
        var wallet = await db.Wallets.Include(w => w.Members).SingleAsync();
        wallet.SplitEnabled.Should().BeTrue();
        wallet.Members.Should().HaveCount(2);
        var authors = await db.Transactions.Where(t => t.WalletId == wallet.Id).Select(t => t.UserId).Distinct().CountAsync();
        authors.Should().Be(2);

        var tomorrow = await DemoData.EnsureAsync(db, "ru", Now.AddDays(1), default);
        tomorrow.Id.Should().NotBe(first.Id);
        (await db.Users.CountAsync()).Should().Be(2, "yesterday's household is gone: the user and the partner of today");
        (await db.Wallets.CountAsync()).Should().Be(1);

        var stats = await UsageStats.BuildAsync(db, Now.AddDays(1), default);
        stats.TotalUsers.Should().Be(0);
        stats.EntriesTotal.Should().Be(0);
    }
}
