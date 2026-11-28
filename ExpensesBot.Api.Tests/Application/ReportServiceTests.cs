using ExpensesBot.Api.Application;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;

namespace ExpensesBot.Api.Tests.Application;

public sealed class ReportServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 16, 9, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private static ReportService Service(ExpensesDbContext db)
    {
        var clock = new FixedTimeProvider(Now);
        return new ReportService(db, new CapitalService(db, clock), new BudgetService(db, clock), clock);
    }

    private static Transaction Entry(long userId, TransactionType type, long amount, int month, TransactionSource source = TransactionSource.App) => new()
    {
        UserId = userId,
        Type = type,
        AmountMinor = amount,
        Currency = "AMD",
        OccurredAtUtc = new DateTime(2026, month, 10, 12, 0, 0, DateTimeKind.Utc),
        CreatedAtUtc = Now,
        Source = source
    };

    [Fact]
    public async Task Months_Averages_AndTheForecast()
    {
        var user = await _database.AddUserAsync();
        await _database.AddAsync(
            // September and October are complete; November is in progress. Nothing before September.
            Entry(user.Id, TransactionType.Income, 400_000_00, 9),
            Entry(user.Id, TransactionType.Expense, 300_000_00, 9),
            Entry(user.Id, TransactionType.Income, 400_000_00, 10),
            Entry(user.Id, TransactionType.Expense, 200_000_00, 10),
            Entry(user.Id, TransactionType.Expense, 100_000_00, 10, TransactionSource.Recurring),
            Entry(user.Id, TransactionType.Expense, 50_000_00, 11),
            new Account { UserId = user.Id, Name = "Card", Currency = "AMD", OpeningBalanceMinor = 1_000_000_00, CreatedAtUtc = Now },
            new RecurringTransaction
            {
                UserId = user.Id, AmountMinor = 100_000_00, Currency = "AMD", Type = TransactionType.Expense,
                Pattern = RecurrencePattern.Monthly, StartDate = new DateOnly(2026, 10, 20), NextRunDate = new DateOnly(2026, 11, 20),
                MaxOccurrences = 3, TimesExecuted = 1, IsActive = true
            });

        await using var db = _database.CreateContext();
        var report = (await Service(db).GetAsync(user.Id, null, "AMD", 12, default)).Value!;

        report.Months.Should().HaveCount(12);
        report.Months[^1].Month.Should().Be(new DateOnly(2026, 11, 1));
        report.AverageIncomeMinor.Should().Be(400_000_00);
        report.AverageExpenseMinor.Should().Be(300_000_00);
        report.SavingsRate.Should().Be(25);
        report.RunwayMonths.Should().BeApproximately(1_000_000.0 / 300_000, 0.1);

        // Outside the plan: 400 000 income and 250 000 spending a month; the plan adds the
        // 100 000 payment on Nov 20, Dec 20 and Jan 20, then stops.
        report.Forecast.Should().HaveCount(12);
        var december = report.Forecast[1];
        december.IncomeMinor.Should().Be(400_000_00);
        december.ExpenseMinor.Should().Be(350_000_00);
        report.Forecast[3].ExpenseMinor.Should().Be(250_000_00, "the payments ended in January");
        report.Structure.ByKind.Should().ContainSingle(p => p.Key == "card" && p.Percent == 100);
    }

    public void Dispose() => _database.Dispose();
}
