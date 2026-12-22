using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Postgres.Tests;

/// <summary>
/// What the data layer must do the same on every database: build the demo household (hundreds of
/// inserts, cascades, a net worth book), keep it out of the statistics, search text in any script,
/// write activity once a day with a raw upsert, and enforce unique and foreign keys.
/// </summary>
public abstract class StorageScenarios
{
    private static readonly DateTime Now = new(2026, 12, 11, 15, 0, 0, DateTimeKind.Utc);

    /// <summary>A fresh, empty database with the current schema.</summary>
    protected abstract Task<ExpensesDbContext> CreateDbAsync();

    /// <summary>Skips the test when this database can't run here.</summary>
    protected virtual void RequireDatabase()
    {
    }

    [SkippableFact]
    public async Task DemoHousehold_IsBuiltRebuiltAndLeftOutOfTheStatistics()
    {
        RequireDatabase();
        await using var db = await CreateDbAsync();

        var user = await DemoData.EnsureAsync(db, "ru", Now, default);
        (await db.Transactions.CountAsync(t => t.UserId == user.Id)).Should().BeGreaterThan(100);
        (await db.Wallets.Include(w => w.Members).SingleAsync()).Members.Should().HaveCount(2);
        (await db.NetWorthSnapshots.CountAsync()).Should().BeGreaterThan(1);

        var tomorrow = await DemoData.EnsureAsync(db, "ru", Now.AddDays(1), default);
        tomorrow.Id.Should().NotBe(user.Id);
        (await db.Users.CountAsync()).Should().Be(2, "yesterday's user, partner and wallet went with their cascades");
        (await db.Transactions.CountAsync(t => t.UserId == user.Id)).Should().Be(0);

        var stats = await UsageStats.BuildAsync(db, Now.AddDays(1), default);
        stats.TotalUsers.Should().Be(0);
    }

    [SkippableFact]
    public async Task TextSearch_FoldsCaseInAnyScript()
    {
        RequireDatabase();
        await using var db = await CreateDbAsync();
        var user = UserFactory.Create(1, "Анна", Languages.Russian, Now);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.Transactions.AddRange(
            Entry(user, "Кофе на вынос"),
            Entry(user, "COFFEE beans"),
            Entry(user, "Такси"));
        await db.SaveChangesAsync();

        var cyrillic = await db.Transactions.Where(t => ExpensesDbContext.Fold(t.Note)!.Contains("кофе")).CountAsync();
        var latin = await db.Transactions.Where(t => ExpensesDbContext.Fold(t.Note)!.Contains("coffee")).CountAsync();

        cyrillic.Should().Be(1);
        latin.Should().Be(1);
    }

    [SkippableFact]
    public async Task Activity_IsWrittenOnceADay_ByTheRawUpsert()
    {
        RequireDatabase();
        await using var db = await CreateDbAsync();
        var user = UserFactory.Create(1, "Анна", Languages.Russian, Now);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Two trackers stand for two processes (the API and the Worker) that both saw the user today.
        await new ActivityTracker().MarkAsync(db, user.Id, ActivityChannel.App, Now, default);
        await new ActivityTracker().MarkAsync(db, user.Id, ActivityChannel.App, Now.AddHours(1), default);

        (await db.UserActivities.CountAsync()).Should().Be(1);
    }

    [SkippableFact]
    public async Task Constraints_AreEnforced()
    {
        RequireDatabase();
        await using var db = await CreateDbAsync();
        var user = UserFactory.Create(1, "Анна", Languages.Russian, Now);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        db.Wallets.AddRange(
            new Wallet { Name = "A", InviteCode = "SAME", CreatedAtUtc = Now },
            new Wallet { Name = "B", InviteCode = "SAME", CreatedAtUtc = Now });
        var duplicate = () => db.SaveChangesAsync();
        await duplicate.Should().ThrowAsync<DbUpdateException>("invite codes are unique");
        db.ChangeTracker.Clear();

        db.Transactions.Add(new Transaction
        {
            UserId = user.Id + 1000, Type = TransactionType.Expense, AmountMinor = 100, Currency = "AMD",
            OccurredAtUtc = Now, CreatedAtUtc = Now
        });
        var orphan = () => db.SaveChangesAsync();
        await orphan.Should().ThrowAsync<DbUpdateException>("an entry needs its user");
    }

    private static Transaction Entry(User user, string note) => new()
    {
        UserId = user.Id, Type = TransactionType.Expense, AmountMinor = 1_000_00, Currency = "AMD", Note = note,
        OccurredAtUtc = Now, CreatedAtUtc = Now
    };
}

/// <summary>The scenarios on SQLite in memory, migrated the way production is.</summary>
public sealed class SqliteStorageTests : StorageScenarios, IDisposable
{
    private readonly Microsoft.Data.Sqlite.SqliteConnection _connection = new("Data Source=:memory:");

    public SqliteStorageTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    protected override Task<ExpensesDbContext> CreateDbAsync()
    {
        var db = new ExpensesDbContext(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(_connection).Options);
        db.Database.Migrate();
        return Task.FromResult(db);
    }
}

/// <summary>The scenarios on a real PostgreSQL with its own migrations; each test gets a database of its own.</summary>
[Collection(PostgresCollection.Name)]
public sealed class PostgresStorageTests(PostgresFixture postgres) : StorageScenarios
{
    protected override void RequireDatabase() => Skip.If(postgres.Unavailable is not null, postgres.Unavailable);

    protected override Task<ExpensesDbContext> CreateDbAsync()
    {
        var connection = PostgresServer.At(postgres.ConnectionString).CreateDatabase($"test_{Guid.NewGuid():N}", migrated: true);
        return Task.FromResult(Open(connection));
    }

    [Fact]
    public void Migrations_MatchTheModel()
    {
        // Compares the model with the snapshot: no server needed, so this one is never skipped.
        using var db = Open("Host=localhost;Database=none");

        db.Database.HasPendingModelChanges().Should().BeFalse(
            "a changed entity needs a migration in ExpensesBot.Data.Postgres as well, see its project file");
    }

    private static ExpensesDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ExpensesDbContext>();
        options.UseExpensesDatabase(DatabaseProvider.Postgres, connectionString);
        return new ExpensesDbContext(options.Options);
    }
}
