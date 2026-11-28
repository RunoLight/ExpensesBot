using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests.Application;

public sealed class CapitalServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private CapitalService Service(ExpensesDbContext db, DateTime? now = null) => new(db, new FixedTimeProvider(now ?? Now));

    [Fact]
    public void Annuity_RepaysTheLoanInItsTerm()
    {
        var payment = LoanMath.Payment(1_200_000_00, 12m, 24);

        payment.Should().BeInRange(5_648_000, 5_649_000, "1.2M at 12% for 2 years is about 56 488 a month");
        LoanMath.PaymentsLeft(1_200_000_00, 12m, payment).Should().Be(24);
        LoanMath.BalanceAfter(1_200_000_00, 12m, payment, 24).Should().Be(0);
        LoanMath.PaymentsLeft(1_000_00, 12m, 10_00).Should().BeNull("10 a month doesn't cover 10 of interest");
    }

    [Fact]
    public async Task Loan_TakenEarlier_OwesWhatIsLeft_AndPlansItsPayments()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();

        var loan = (await Service(db).CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "Car loan", "loan", "AMD", 1_200_000_00, 12m, 24, new DateOnly(2026, 6, 10)), default)).Value!;

        // June to November: six payments made.
        loan.BalanceMinor.Should().Be(LoanMath.BalanceAfter(1_200_000_00, 12m, loan.MonthlyPaymentMinor, 6));
        loan.NextPaymentDate.Should().Be(new DateOnly(2026, 12, 10));
        loan.PaymentsLeft.Should().Be(18);
        loan.PayoffDate.Should().Be(new DateOnly(2028, 5, 10));

        var rule = await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.LiabilityId == loan.Id);
        rule.AmountMinor.Should().Be(loan.MonthlyPaymentMinor);
        rule.MaxOccurrences.Should().Be(24);
        rule.TimesExecuted.Should().Be(6);
        rule.NextRunDate.Should().Be(new DateOnly(2026, 12, 10));
        (await db.Categories.AnyAsync(c => c.Id == rule.CategoryId && c.Name == "Car loan")).Should().BeTrue();
    }

    [Fact]
    public async Task ARegularPayment_LowersTheBalanceByItsPrincipal()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var loan = (await Service(db).CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "Loan", null, "AMD", 100_000_00, 12m, 10, new DateOnly(2026, 12, 1)), default)).Value!;

        var rule = await db.RecurringTransactions.SingleAsync(r => r.LiabilityId == loan.Id);
        await RecurringRuns.RecordAsync(db, rule, Now, user.Id, "en", TransactionSource.Recurring, Now, default);
        await db.SaveChangesAsync();

        var after = await db.Liabilities.AsNoTracking().SingleAsync(l => l.Id == loan.Id);
        after.BalanceMinor.Should().Be(100_000_00 - (loan.MonthlyPaymentMinor - 1_000_00), "the first 1 000 of the payment is interest");
    }

    [Fact]
    public async Task EarlyRepayment_ShortensTheTerm_OrLowersThePayment()
    {
        var user = await _database.AddUserAsync();
        var account = new Account { UserId = user.Id, Name = "Card", Currency = "AMD", OpeningBalanceMinor = 1_000_000_00, CreatedAtUtc = Now };
        await _database.AddAsync(account);
        await using var db = _database.CreateContext();

        var term = (await Service(db).CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "A", null, "AMD", 1_200_000_00, 12m, 24, new DateOnly(2026, 12, 10)), default)).Value!;
        var shorter = (await Service(db).RepayAsync(user.Id, term.Id, new RepayLiabilityRequest(400_000_00, "term", account.Id), default)).Value!;

        shorter.MonthlyPaymentMinor.Should().Be(term.MonthlyPaymentMinor);
        shorter.PaymentsLeft.Should().BeLessThan(24);
        (await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.LiabilityId == term.Id)).MaxOccurrences.Should().Be(shorter.PaymentsLeft);
        (await db.Transfers.AsNoTracking().SingleAsync()).FromAmountMinor.Should().Be(400_000_00);

        var pay = (await Service(db).CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "B", null, "AMD", 1_200_000_00, 12m, 24, new DateOnly(2026, 12, 10)), default)).Value!;
        var lower = (await Service(db).RepayAsync(user.Id, pay.Id, new RepayLiabilityRequest(400_000_00, "payment"), default)).Value!;

        lower.PaymentsLeft.Should().Be(24);
        lower.MonthlyPaymentMinor.Should().BeLessThan(pay.MonthlyPaymentMinor);
        (await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.LiabilityId == pay.Id)).AmountMinor.Should().Be(lower.MonthlyPaymentMinor);
    }

    [Fact]
    public async Task RepayingEverything_ClosesTheDebt_AndStopsItsPayments()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var loan = (await Service(db).CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "Loan", null, "AMD", 50_000_00, 0m, 5, new DateOnly(2026, 12, 1)), default)).Value!;

        var repaid = (await Service(db).RepayAsync(user.Id, loan.Id, new RepayLiabilityRequest(50_000_00), default)).Value!;

        repaid.IsClosed.Should().BeTrue();
        (await db.RecurringTransactions.AsNoTracking().SingleAsync(r => r.LiabilityId == loan.Id)).IsActive.Should().BeFalse();
        (await Service(db).RepayAsync(user.Id, loan.Id, new RepayLiabilityRequest(1_00), default)).Error!.Kind.Should().Be(ErrorKind.Conflict);
    }

    [Fact]
    public async Task NetWorth_IsAccountsPlusAssetsMinusDebts_AndKeepsAMonthlyHistory()
    {
        var user = await _database.AddUserAsync();
        await _database.AddAsync(new Account { UserId = user.Id, Name = "Cash", Currency = "AMD", OpeningBalanceMinor = 300_000_00, CreatedAtUtc = Now });
        await using var db = _database.CreateContext();
        var service = Service(db);

        var flat = (await service.CreateAssetAsync(user.Id, new CreateAssetRequest("Flat", "realestate", "AMD", 40_000_000_00, Date: new DateOnly(2026, 10, 15)), default)).Value!;
        await service.CreateLiabilityAsync(user.Id, new CreateLiabilityRequest(
            "Mortgage", "mortgage", "AMD", 30_000_000_00, 10m, 240, new DateOnly(2026, 12, 5), AddPayment: false), default);

        var october = (await Service(db, new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc)).GetAsync(user.Id, null, "AMD", default)).Value!;
        var revalued = (await service.ValueAssetAsync(user.Id, flat.Id, new ValueAssetRequest(42_000_000_00), default)).Value!;
        var capital = (await service.GetAsync(user.Id, null, "AMD", default)).Value!;

        revalued.ChangeMinor.Should().Be(2_000_000_00);
        capital.AccountsMinor.Should().Be(300_000_00);
        capital.AssetsMinor.Should().Be(42_000_000_00);
        capital.LiabilitiesMinor.Should().Be(30_000_000_00);
        capital.NetWorthMinor.Should().Be(12_300_000_00);
        capital.History.Select(h => h.Month).Should().Equal(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1));
        capital.History[^1].NetWorthMinor.Should().Be(12_300_000_00);
        october.Assets.Should().ContainSingle();
    }

    [Fact]
    public async Task AWalletsCapital_IsOnlyForItsMembers()
    {
        var owner = await _database.AddUserAsync(1);
        var stranger = await _database.AddUserAsync(2);
        var wallet = new Wallet { Name = "Family", InviteCode = "ABCD2345", CreatedAtUtc = Now };
        wallet.Members.Add(new WalletMember { UserId = owner.Id, Role = WalletRole.Owner, JoinedAtUtc = Now });
        await _database.AddAsync(wallet);
        await using var db = _database.CreateContext();

        (await Service(db).CreateAssetAsync(owner.Id, new CreateAssetRequest("Car", "vehicle", "USD", 15_000_00, wallet.Id), default))
            .IsSuccess.Should().BeTrue();
        (await Service(db).GetAsync(stranger.Id, wallet.Id, null, default)).Error!.Kind.Should().Be(ErrorKind.NotFound);
        (await Service(db).GetAsync(owner.Id, wallet.Id, "USD", default)).Value!.AssetsMinor.Should().Be(15_000_00);
    }

    public void Dispose() => _database.Dispose();
}
