using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Accounts;
using ExpensesBot.Api.Contracts.Reserves;
using ExpensesBot.Api.Contracts.Wallets;
using ExpensesBot.Api.Services;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests.Application;

public class ReservePlanTests
{
    private static readonly DateOnly Today = new(2026, 11, 9);

    [Fact]
    public void YearlyPayment_IsATwelfthAMonth_AndALateStartCatchesUp()
    {
        // Insurance of 120 000 due next November: 10 000 a month, on track from the start.
        var fresh = ReservePlan.For(12_000_000, 0, 12, new DateOnly(2027, 11, 1), Today);
        fresh.MonthsLeft.Should().Be(12);
        fresh.MonthlyEven.Should().Be(1_000_000);
        fresh.MonthlyNow.Should().Be(1_000_000);
        fresh.IsBehind(0).Should().BeFalse();

        // Started with four months to go and 20 000 saved: the rest over those four months.
        var late = ReservePlan.For(12_000_000, 2_000_000, 12, new DateOnly(2027, 3, 1), Today);
        late.MonthsLeft.Should().Be(4);
        late.MonthlyNow.Should().Be(2_500_000);
        late.ExpectedSaved.Should().Be(8_000_000, "eight of twelve months have passed");
        late.IsBehind(2_000_000).Should().BeTrue();
    }

    [Fact]
    public void DueThisMonthOrOverdue_AsksForWhatIsMissing()
    {
        var plan = ReservePlan.For(100_000, 30_000, 6, new DateOnly(2026, 11, 2), Today);
        plan.MonthsLeft.Should().Be(1);
        plan.MonthlyNow.Should().Be(70_000);
        plan.DaysLeft.Should().Be(-7);
        ReservePlan.For(100_000, 150_000, 6, new DateOnly(2027, 1, 1), Today).MonthlyNow.Should().Be(0);
    }

    [Fact]
    public void NextAfter_KeepsTheDayWhereTheMonthHasIt()
    {
        ReservePlan.NextAfter(new DateOnly(2026, 1, 31), 1).Should().Be(new DateOnly(2026, 2, 28));
        ReservePlan.NextAfter(new DateOnly(2026, 11, 15), 12).Should().Be(new DateOnly(2027, 11, 15));
    }
}

public class ReserveServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private static ReserveService Reserves(ExpensesDbContext db) => new(db, new FixedTimeProvider(Now));

    private static AccountService Accounts(ExpensesDbContext db) =>
        new(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));

    [Fact]
    public async Task SetAsideIntoTheSavingsAccount_ThenPay_RecordsTheExpenseAndMovesTheDateOn()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var card = (await Accounts(db).CreateAsync(user.Id, new CreateAccountRequest("Card", "card", "AMD", 50_000_000), default)).Value!;
        var savings = (await Accounts(db).CreateAsync(user.Id, new CreateAccountRequest("Savings", "deposit", "AMD"), default)).Value!;
        var service = Reserves(db);

        var created = (await service.CreateAsync(user.Id, new CreateReserveRequest(
            "Car insurance", "payment", 12_000_000, "AMD", 12, new DateOnly(2027, 11, 9), AccountId: savings.Id), default)).Value!;
        created.MonthlyNow.Should().Be(1_000_000);
        created.Status.Should().Be("on-track");
        created.CategoryName.Should().Be("Car insurance", "a category is made for the payment");

        var afterSetAside = (await service.SetAsideAsync(user.Id, created.Id, new SetAsideRequest(3_000_000, card.Id), default)).Value!;
        afterSetAside.SavedMinor.Should().Be(3_000_000);

        var balances = (await Accounts(db).GetAllAsync(user.Id, "AMD", default)).Accounts.ToDictionary(a => a.Id, a => a.BalanceMinor);
        balances[card.Id].Should().Be(47_000_000);
        balances[savings.Id].Should().Be(3_000_000);

        var paid = (await service.PayAsync(user.Id, created.Id, new PayReserveRequest(11_500_000), default)).Value!;
        paid.Reserve.SavedMinor.Should().Be(0);
        paid.Reserve.NextDueDate.Should().Be(new DateOnly(2028, 11, 9));

        var expense = await db.Transactions.SingleAsync(t => t.Id == paid.TransactionId);
        expense.Type.Should().Be(TransactionType.Expense);
        expense.AmountMinor.Should().Be(11_500_000);
        expense.AccountId.Should().Be(savings.Id, "paid from the savings account by default");
        expense.CategoryId.Should().Be(created.CategoryId);

        var all = await service.GetAllAsync(user.Id, default);
        all.MonthlyTotal.Should().Be(500_000, "120 000 over the 24 months to the next payment");
    }

    [Fact]
    public async Task WalletReserve_IsSeenByMembers_AndRejectsAPersonalAccount()
    {
        var owner = await _database.AddUserAsync(1);
        var partner = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var wallets = new WalletService(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));
        var wallet = (await wallets.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        (await wallets.JoinAsync(partner.Id, new JoinWalletRequest(wallet.InviteCode!), default)).IsSuccess.Should().BeTrue();
        var personal = (await Accounts(db).CreateAsync(owner.Id, new CreateAccountRequest("Mine", "card", "AMD"), default)).Value!;

        var service = Reserves(db);
        (await service.CreateAsync(owner.Id, new CreateReserveRequest(
            "Vacation", "payment", 1_000_000, "AMD", 12, new DateOnly(2027, 6, 1), AccountId: personal.Id, WalletId: wallet.Id), default))
            .Error!.Kind.Should().Be(ErrorKind.Validation);

        var reserve = (await service.CreateAsync(owner.Id, new CreateReserveRequest(
            "Vacation", "payment", 1_000_000, "AMD", 12, new DateOnly(2027, 6, 1), WalletId: wallet.Id), default)).Value!;

        (await service.GetAllAsync(partner.Id, default)).Items.Should().ContainSingle(r => r.Id == reserve.Id);
        (await service.SetAsideAsync(partner.Id, reserve.Id, new SetAsideRequest(100_000), default)).Value!.SavedMinor.Should().Be(100_000);

        var stranger = await _database.AddUserAsync(3);
        (await service.GetAllAsync(stranger.Id, default)).Items.Should().BeEmpty();
        (await service.DeleteAsync(stranger.Id, reserve.Id, default)).Error!.Kind.Should().Be(ErrorKind.NotFound);
    }

    [Fact]
    public async Task Validation_RejectsBadIntervalsAndKinds()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var service = Reserves(db);

        (await service.CreateAsync(user.Id, new CreateReserveRequest("Laptop", "replacement", 60_000_000, "AMD", 0, new DateOnly(2029, 1, 1)), default))
            .Error!.Kind.Should().Be(ErrorKind.Validation);
        (await service.CreateAsync(user.Id, new CreateReserveRequest("Laptop", "gift", 60_000_000, "AMD", 36, new DateOnly(2029, 1, 1)), default))
            .Error!.Kind.Should().Be(ErrorKind.Validation);

        var laptop = (await service.CreateAsync(user.Id, new CreateReserveRequest("Laptop", "replacement", 72_000_000, "AMD", 36, new DateOnly(2029, 11, 1)), default)).Value!;
        laptop.Kind.Should().Be("replacement");
        laptop.MonthlyEven.Should().Be(2_000_000);
    }

    public void Dispose() => _database.Dispose();
}
