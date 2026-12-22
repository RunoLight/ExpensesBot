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
    public async Task ARuleThatCantBeSaved_DoesNotHoldUpTheOthers()
    {
        var blocked = await AddRuleAsync(new DateOnly(2026, 11, 28), new DateOnly(2026, 11, 28));
        await using var db = CreateContext();
        var userId = await db.Users.Select(u => u.Id).SingleAsync();
        db.RecurringTransactions.Add(new RecurringTransaction
        {
            UserId = userId, AmountMinor = 2_000, Currency = "AMD", StartDate = new DateOnly(2026, 11, 28), NextRunDate = new DateOnly(2026, 11, 28)
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Someone edits the first rule after this pass has read it.
        await db.RecurringTransactions.SingleAsync(r => r.Id == blocked);
        await db.RecurringTransactions.Where(r => r.Id == blocked).ExecuteUpdateAsync(s => s.SetProperty(r => r.Version, 7));

        (await Worker.RecordDueRecurringAsync(db, Now, default)).Should().Be(1);
        (await db.Transactions.Select(t => t.AmountMinor).ToListAsync()).Should().Equal(2_000);
        (await Worker.RecordDueRecurringAsync(db, Now, default)).Should().Be(1, "the next pass reads the rule afresh");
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

public sealed class MonthlyReportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 1, 17, 5, 0, DateTimeKind.Utc);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MonthlyReportTests()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.Migrate();
    }

    private ExpensesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(_connection).Options);

    private static Transaction Entry(long userId, TransactionType type, long amount, int month, int day) => new()
    {
        UserId = userId,
        Type = type,
        AmountMinor = amount,
        Currency = "AMD",
        OccurredAtUtc = new DateTime(2026, month, day, 12, 0, 0, DateTimeKind.Utc),
        CreatedAtUtc = Now
    };

    [Fact]
    public async Task OnTheFirst_TheMonthIsSummed_WithAReconcileButton_Once()
    {
        await using var db = CreateContext();
        var user = UserFactory.Create(1, "Vasya", "ru");
        var quiet = UserFactory.Create(2, "Quiet");
        db.Users.AddRange(user, quiet);
        await db.SaveChangesAsync();
        quiet.MonthlyReport = false;
        db.Transactions.AddRange(
            Entry(user.Id, TransactionType.Income, 500_000_00, 11, 5),
            Entry(user.Id, TransactionType.Expense, 300_000_00, 11, 10),
            Entry(user.Id, TransactionType.Expense, 200_000_00, 10, 10),
            Entry(quiet.Id, TransactionType.Expense, 1_000_00, 11, 10));
        await db.SaveChangesAsync();

        var ledger = new NotificationLedger(db);
        (await Worker.QueueMonthlyReportsAsync(db, ledger, Now, default)).Should().Be(1);
        (await Worker.QueueMonthlyReportsAsync(db, ledger, Now.AddMinutes(5), default)).Should().Be(0);

        var message = await db.OutboxMessages.SingleAsync();
        message.UserId.Should().Be(user.Id);
        message.Kind.Should().Be(OutboxKind.MonthlyReport);
        message.Text.Should().Contain("Итоги ноября").And.Contain("Доходы: 500").And.Contain("40% дохода")
            .And.Contain("на 50% больше").And.Contain("Сверьте");
        message.ButtonScreen.Should().Be(MiniAppLinks.Reconcile);
    }

    public void Dispose() => _connection.Dispose();
}

public class BotAccountsTests
{
    [Fact]
    public void Callbacks_RoundTrip()
    {
        BotAccounts.TryParsePick(BotAccounts.Pick(42), out var pick).Should().BeTrue();
        pick.Should().Be(42);

        var settle = BotAccounts.Settle(123456, 987654321, 1_500_000_00, "AMD");
        System.Text.Encoding.UTF8.GetByteCount(settle).Should().BeLessThanOrEqualTo(64);
        BotAccounts.TryParseSettle(settle, out var wallet, out var to, out var minor, out var currency).Should().BeTrue();
        (wallet, to, minor, currency).Should().Be((123456L, 987654321L, 1_500_000_00L, "AMD"));
        BotAccounts.TryParseSettle("st:1:2:3:XYZ", out _, out _, out _, out _).Should().BeFalse();

        BotAccounts.TryParseSet(BotAccounts.Set(42, 7), out var tx, out var account).Should().BeTrue();
        (tx, account).Should().Be((42L, (long?)7));
        BotAccounts.TryParseSet(BotAccounts.Set(42, null), out _, out var none).Should().BeTrue();
        none.Should().BeNull();

        BotAccounts.TryParseDefault(BotAccounts.Default(null), out var noDefault).Should().BeTrue();
        noDefault.Should().BeNull();
        BotAccounts.TryParseSetAside(BotAccounts.SetAside(5), out var reserve).Should().BeTrue();
        reserve.Should().Be(5);

        BotAccounts.TryParseSet("ac:1", out _, out _).Should().BeFalse();
        BotAccounts.TryParsePick("mv:1:2", out _).Should().BeFalse();
    }
}

public class SpokenNumbersTests
{
    [Theory]
    [InlineData("полторы тысячи кофе", "1500 кофе")]
    [InlineData("две тысячи триста такси", "2300 такси")]
    [InlineData("пятьсот рублей метро", "500 рублей метро")]
    [InlineData("сто двадцать пять тысяч зарплата", "125000 зарплата")]
    [InlineData("fifteen hundred coffee", "1500 coffee")]
    [InlineData("a thousand dram lunch", "1000 dram lunch")]
    [InlineData("1500 кофе", "1500 кофе")]
    [InlineData("кофе с собой", "кофе с собой")]
    public void WordsBecomeDigits(string spoken, string expected) =>
        SpokenNumbers.Normalize(spoken).Should().Be(expected);
}
