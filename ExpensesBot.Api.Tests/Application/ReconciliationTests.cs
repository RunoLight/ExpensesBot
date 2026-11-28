using ExpensesBot.Api.Application;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Contracts.Reconciliation;
using ExpensesBot.Api.Services;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests.Application;

public sealed class ReconciliationTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private static ReconciliationService Service(ExpensesDbContext db)
    {
        var clock = new FixedTimeProvider(Now);
        return new ReconciliationService(db, new AccountService(db, new ExchangeRateProvider(db, clock), clock), new CapitalService(db, clock), clock);
    }

    [Fact]
    public async Task OneSave_UpdatesBalancesValuesDebtsAndPlans()
    {
        var user = await _database.AddUserAsync();
        var card = new Account { UserId = user.Id, Name = "Card", Currency = "AMD", OpeningBalanceMinor = 25_000_00, CreatedAtUtc = Now };
        var insurance = new Reserve { UserId = user.Id, Name = "Insurance", Currency = "AMD", AmountMinor = 30_000_00, IntervalMonths = 12, NextDueDate = new DateOnly(2027, 3, 1), CreatedAtUtc = Now };
        var rent = new RecurringTransaction { UserId = user.Id, AmountMinor = 150_000_00, Currency = "AMD", Pattern = RecurrencePattern.Monthly, StartDate = new DateOnly(2026, 1, 1), NextRunDate = new DateOnly(2026, 12, 1), IsActive = true };
        await _database.AddAsync(card, insurance, rent);

        await using var db = _database.CreateContext();
        var flat = (await new CapitalService(db, new FixedTimeProvider(Now)).CreateAssetAsync(user.Id,
            new CreateAssetRequest("Flat", "realestate", "AMD", 40_000_000_00, Date: new DateOnly(2026, 1, 1)), default)).Value!;

        var before = (await Service(db).GetAsync(user.Id, null, default)).Value!;
        before.Accounts.Should().ContainSingle(a => a.BalanceMinor == 25_000_00);
        before.LastReconciledAtUtc.Should().BeNull();

        var result = (await Service(db).ApplyAsync(user.Id, new ReconcileRequest(
            Accounts: [new AccountBalanceChange(card.Id, 30_000_00)],
            NewAccounts: [new NewAccountBalance("Cash", "cash", "AMD", 30_000_00), new NewAccountBalance("Rubles", "card", "RUB", 30_000_00)],
            Assets: [new AssetValueChange(flat.Id, 41_000_000_00)],
            Reserves: [new ReserveChange(insurance.Id, 29_000_00, 5_000_00)],
            Recurring: [new AmountChange(rent.Id, 150_000_00)]), default)).Value!;

        result.Changed.Should().Be(5, "the rent didn't change");

        var after = (await Service(db).GetAsync(user.Id, null, default)).Value!;
        after.Accounts.Single(a => a.Id == card.Id).BalanceMinor.Should().Be(30_000_00);
        after.Accounts.Select(a => a.Name).Should().Contain(["Cash", "Rubles"]);
        after.Assets.Single().ValueMinor.Should().Be(41_000_000_00);
        after.Reserves.Single().AmountMinor.Should().Be(29_000_00);
        after.Reserves.Single().SavedMinor.Should().Be(5_000_00);
        after.LastReconciledAtUtc.Should().Be(Now);
        (await db.Transfers.SingleAsync()).Note.Should().Be("Reconciliation");
    }

    [Fact]
    public async Task AFailingChange_SavesNothing()
    {
        var user = await _database.AddUserAsync();
        var card = new Account { UserId = user.Id, Name = "Card", Currency = "AMD", CreatedAtUtc = Now };
        await _database.AddAsync(card);
        await using var db = _database.CreateContext();

        var result = await Service(db).ApplyAsync(user.Id, new ReconcileRequest(
            Accounts: [new AccountBalanceChange(card.Id, 10_000_00)],
            NewAccounts: [new NewAccountBalance("", "cash", "AMD", 1_00)]), default);

        result.IsSuccess.Should().BeFalse();
        await using var fresh = _database.CreateContext();
        (await fresh.Transfers.CountAsync()).Should().Be(0);
        (await fresh.Users.SingleAsync()).LastReconciledAtUtc.Should().BeNull();
    }

    public void Dispose() => _database.Dispose();
}

public sealed class AccountHistoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    [Fact]
    public async Task BalanceByDay_CountsEntriesAndTransfersUpToEachDay()
    {
        var user = await _database.AddUserAsync();
        var card = new Account { UserId = user.Id, Name = "Card", Currency = "AMD", OpeningBalanceMinor = 100_000_00, CreatedAtUtc = Now };
        var cash = new Account { UserId = user.Id, Name = "Cash", Currency = "AMD", CreatedAtUtc = Now };
        await _database.AddAsync(card, cash);
        await _database.AddAsync(
            new Transaction { UserId = user.Id, AccountId = card.Id, Type = TransactionType.Expense, AmountMinor = 10_000_00, Currency = "AMD", OccurredAtUtc = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc) },
            new Transfer { UserId = user.Id, FromAccountId = card.Id, ToAccountId = cash.Id, FromAmountMinor = 20_000_00, ToAmountMinor = 20_000_00, OccurredAtUtc = new DateTime(2026, 11, 25, 10, 0, 0, DateTimeKind.Utc), CreatedAtUtc = Now });

        await using var db = _database.CreateContext();
        var clock = new FixedTimeProvider(Now);
        var service = new AccountService(db, new ExchangeRateProvider(db, clock), clock);

        var history = (await service.GetHistoryAsync(user.Id, card.Id, new DateOnly(2026, 11, 19), new DateOnly(2026, 11, 26), default)).Value!;

        history.Days.Should().HaveCount(8);
        history.Days[0].BalanceMinor.Should().Be(100_000_00);
        history.Days[1].BalanceMinor.Should().Be(90_000_00, "the 20th's expense");
        history.Days[^1].BalanceMinor.Should().Be(70_000_00, "the 25th's transfer out");
        history.MinMinor.Should().Be(70_000_00);

        var oneDay = (await service.GetHistoryAsync(user.Id, card.Id, new DateOnly(2026, 11, 21), new DateOnly(2026, 11, 21), default)).Value!;
        oneDay.Days.Should().ContainSingle().Which.BalanceMinor.Should().Be(90_000_00);
    }

    public void Dispose() => _database.Dispose();
}
