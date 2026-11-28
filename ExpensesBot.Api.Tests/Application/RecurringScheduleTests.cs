using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Budgets;
using ExpensesBot.Api.Contracts.RecurringTransactions;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests.Application;

public sealed class RecurringScheduleTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private RecurringTransactionService Service(ExpensesDbContext db) => new(db, new FixedTimeProvider(Now));

    [Fact]
    public async Task Loan_StartedAYearAgo_KeepsItsDay_AndCountsPaymentsAlreadyMade()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var rule = (await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            50_000_00, "AMD", null, "Loan", "Monthly", new DateOnly(2025, 12, 15), MaxOccurrences: 30), default)).Value!;

        rule.NextRunDate.Should().Be(new DateOnly(2026, 12, 15));
        rule.TimesExecuted.Should().Be(12, "Dec 2025 to Nov 2026 have passed");
        rule.RemainingOccurrences.Should().Be(18);
        rule.LastDate.Should().Be(new DateOnly(2028, 5, 15));
    }

    [Fact]
    public async Task Quarterly_FourPayments_EndNineMonthsAfterTheFirst()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var rule = (await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            9_000_00, "AMD", null, "Water", "Monthly", new DateOnly(2026, 12, 10), MaxOccurrences: 4, Interval: 3), default)).Value!;

        rule.Interval.Should().Be(3);
        rule.LastDate.Should().Be(new DateOnly(2027, 9, 10));
        rule.RemainingOccurrences.Should().Be(4);

        var invalid = await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            1_00, "AMD", null, null, "Monthly", Interval: 0), default);
        invalid.Error!.Kind.Should().Be(ErrorKind.Validation);
    }

    [Fact]
    public async Task EndBeforeStart_IsRejected()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var result = await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            1_000, "AMD", null, null, "Monthly", new DateOnly(2026, 12, 1), EndDate: new DateOnly(2026, 11, 1)), default);

        result.Error!.Kind.Should().Be(ErrorKind.Validation);
    }

    [Fact]
    public async Task PayingEarly_RecordsToday_AndKeepsTheNextPaymentOnItsDay()
    {
        var user = await _database.AddUserAsync();
        var account = new Account { UserId = user.Id, Name = "Card", Currency = "AMD", CreatedAtUtc = Now };
        await _database.AddAsync(account);
        await using var db = _database.CreateContext();

        var rule = (await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            10_000, "AMD", null, "Rent", "Monthly", new DateOnly(2026, 12, 3), MaxOccurrences: 2, AccountId: account.Id), default)).Value!;

        var paid = await Service(db).ExecuteNowAsync(user.Id, rule.Id, default);
        paid.Value!.AccountId.Should().Be(account.Id);

        var stored = await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.Id == rule.Id);
        stored.NextRunDate.Should().Be(new DateOnly(2027, 1, 3));
        stored.IsActive.Should().BeTrue();

        await Service(db).ExecuteNowAsync(user.Id, rule.Id, default);
        (await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.Id == rule.Id)).IsActive
            .Should().BeFalse("both payments are made");
    }

    [Fact]
    public async Task ChangingTheDay_MovesTheNextPayment()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var rule = (await Service(db).CreateAsync(user.Id, new CreateRecurringTransactionRequest(
            10_000, "AMD", null, "Gym", "Monthly", new DateOnly(2026, 12, 3)), default)).Value!;

        var updated = (await Service(db).UpdateAsync(user.Id, rule.Id, new UpdateRecurringTransactionRequest(
            10_000, "AMD", null, null, true, StartDate: new DateOnly(2026, 12, 20), End: "count", MaxOccurrences: 6), default)).Value!;

        updated.NextRunDate.Should().Be(new DateOnly(2026, 12, 20));
        updated.LastDate.Should().Be(new DateOnly(2027, 5, 20));
    }

    [Fact]
    public async Task MonthlyBudget_CountsOnlyThisMonth()
    {
        var user = await _database.AddUserAsync();
        await _database.AddAsync(
            new Transaction { UserId = user.Id, AmountMinor = 5_000, Currency = "AMD", Type = TransactionType.Expense, OccurredAtUtc = new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc) },
            new Transaction { UserId = user.Id, AmountMinor = 7_000, Currency = "AMD", Type = TransactionType.Expense, OccurredAtUtc = new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc) });
        await using var db = _database.CreateContext();
        var budgets = new BudgetService(db, new FixedTimeProvider(Now));

        var created = (await budgets.CreateAsync(user.Id, new CreateBudgetRequest(
            20_000, "AMD", null, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), null, Period: "monthly"), default)).Value!;

        created.Period.Should().Be("monthly");
        created.SpentAmountMinor.Should().Be(7_000);
        created.StartDateUtc.Should().Be(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        created.LastDateUtc.Should().BeNull();
    }

    [Fact]
    public async Task CustomBudget_StillNeedsAnEnd()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var result = await new BudgetService(db, new FixedTimeProvider(Now)).CreateAsync(user.Id,
            new CreateBudgetRequest(20_000, "AMD", null, Now, null), default);

        result.Error!.Kind.Should().Be(ErrorKind.Validation);
    }

    public void Dispose() => _database.Dispose();
}
