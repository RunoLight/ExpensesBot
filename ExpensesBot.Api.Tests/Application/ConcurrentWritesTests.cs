using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Contracts.Reserves;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.Api.Tests.Application;

/// <summary>
/// The API and the Worker change the same rows from two processes. Each test uses separate connections to
/// one database file; loading a row into a context first pins the state "both have read, neither has written".
/// </summary>
public sealed class ConcurrentWritesTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"expensesbot-{Guid.NewGuid():N}.db");
    private readonly TimeProvider _clock = new FixedTimeProvider(Now);

    public ConcurrentWritesTests()
    {
        using var db = Open();
        db.Database.Migrate();
    }

    private ExpensesDbContext Open() =>
        new(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite($"Data Source={_file};Pooling=False").Options);

    private async Task<User> AddUserAsync()
    {
        await using var db = Open();
        var user = UserFactory.Create(1, "Test");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<T> AddAsync<T>(T entity) where T : class
    {
        await using var db = Open();
        db.Add(entity);
        await db.SaveChangesAsync();
        return entity;
    }

    private Task<Liability> AddDebtAsync(long userId) => AddAsync(new Liability
    {
        UserId = userId, Name = "Loan", Currency = "AMD", PrincipalMinor = 1_000_000, BalanceMinor = 1_000_000,
        MonthlyPaymentMinor = 10_000, FirstPaymentDate = Today, BalanceDate = Today, CreatedAtUtc = Now
    });

    private Task<RecurringTransaction> AddDueRuleAsync(long userId) => AddAsync(new RecurringTransaction
    {
        UserId = userId, AmountMinor = 5_000, Currency = "AMD", StartDate = Today, NextRunDate = Today, CreatedAtUtc = Now
    });

    [Fact]
    public async Task ARepayment_ThatReadTheOldBalance_StillCounts()
    {
        var user = await AddUserAsync();
        var debt = await AddDebtAsync(user.Id);

        await using var first = Open();
        await using var second = Open();
        await first.Liabilities.SingleAsync();
        await second.Liabilities.SingleAsync();

        (await new CapitalService(first, _clock).RepayAsync(user.Id, debt.Id, new RepayLiabilityRequest(100_000), default)).IsSuccess.Should().BeTrue();
        var result = await new CapitalService(second, _clock).RepayAsync(user.Id, debt.Id, new RepayLiabilityRequest(100_000), default);

        result.Value!.BalanceMinor.Should().Be(800_000, "the second repayment is taken off what the first one left");
    }

    [Fact]
    public async Task RepaymentsInParallel_AreAllCounted()
    {
        var user = await AddUserAsync();
        var debt = await AddDebtAsync(user.Id);
        var account = await AddAsync(new Account { UserId = user.Id, Name = "Card", Currency = "AMD", CreatedAtUtc = Now });

        var results = await Task.WhenAll(Enumerable.Range(0, ConcurrentWrites.MaxAttempts).Select(_ => Task.Run(async () =>
        {
            await using var db = Open();
            return await new CapitalService(db, _clock).RepayAsync(user.Id, debt.Id, new RepayLiabilityRequest(100_000, FromAccountId: account.Id), default);
        })));

        results.Should().OnlyContain(r => r.IsSuccess);
        await using var check = Open();
        (await check.Liabilities.SingleAsync()).BalanceMinor.Should().Be(500_000);
        (await check.Transfers.CountAsync()).Should().Be(5, "a retried repayment must not leave a second transfer behind");
    }

    [Fact]
    public async Task SettingAside_AddsToWhatSomeoneElseJustSetAside()
    {
        var user = await AddUserAsync();
        var reserve = await AddAsync(new Reserve
        {
            UserId = user.Id, Name = "Insurance", Currency = "AMD", AmountMinor = 100_000, NextDueDate = Today.AddMonths(6), CreatedAtUtc = Now
        });

        await using var first = Open();
        await using var second = Open();
        await second.Reserves.SingleAsync();

        await new ReserveService(first, _clock).SetAsideAsync(user.Id, reserve.Id, new SetAsideRequest(10_000), default);
        var result = await new ReserveService(second, _clock).SetAsideAsync(user.Id, reserve.Id, new SetAsideRequest(10_000), default);

        result.Value!.SavedMinor.Should().Be(20_000);
    }

    [Fact]
    public async Task PayingNow_WhatTheWorkerIsRecording_IsRefused_NotPaidTwice()
    {
        var user = await AddUserAsync();
        var rule = await AddDueRuleAsync(user.Id);

        await using var app = Open();
        await using var worker = Open();
        await app.RecurringTransactions.SingleAsync();

        var due = await worker.RecurringTransactions.SingleAsync();
        await RecurringRuns.RecordAsync(worker, due, Now, user.Id, "en", TransactionSource.Recurring, Now, default);
        await worker.SaveChangesAsync();

        var result = await new RecurringTransactionService(app, _clock).ExecuteNowAsync(user.Id, rule.Id, default);

        result.Error!.Kind.Should().Be(ErrorKind.Conflict);
        await using var check = Open();
        (await check.Transactions.SingleAsync()).DueDate.Should().Be(Today);
        (await check.RecurringTransactions.SingleAsync()).NextRunDate.Should().Be(Today.AddMonths(1), "the next payment isn't touched");
    }

    [Fact]
    public async Task TheDatabase_RefusesASecondEntryForOnePayment()
    {
        var user = await AddUserAsync();
        var rule = await AddDueRuleAsync(user.Id);
        Transaction Entry() => new()
        {
            UserId = user.Id, AmountMinor = 5_000, Currency = "AMD", RecurringTransactionId = rule.Id, DueDate = Today, OccurredAtUtc = Now, CreatedAtUtc = Now
        };

        await AddAsync(Entry());
        var again = () => AddAsync(Entry());

        await again.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task ARuleMovedBackToAPaidDay_GoesOnToTheNextOne()
    {
        var user = await AddUserAsync();
        var rule = await AddDueRuleAsync(user.Id);
        await using var db = Open();
        var service = new RecurringTransactionService(db, _clock);
        await service.ExecuteNowAsync(user.Id, rule.Id, default);
        await db.RecurringTransactions.ExecuteUpdateAsync(s => s.SetProperty(r => r.NextRunDate, Today));
        db.ChangeTracker.Clear();

        (await service.ExecuteNowAsync(user.Id, rule.Id, default)).IsSuccess.Should().BeTrue();

        (await db.Transactions.OrderBy(t => t.Id).Select(t => t.DueDate).ToListAsync()).Should().Equal(Today, Today.AddMonths(1));
    }

    [Fact]
    public async Task DeletingAPayment_LetsItBeMadeAgain()
    {
        var user = await AddUserAsync();
        var rule = await AddDueRuleAsync(user.Id);
        await using var db = Open();
        var service = new RecurringTransactionService(db, _clock);
        var paid = (await service.ExecuteNowAsync(user.Id, rule.Id, default)).Value!;

        (await new TransactionService(db, _clock).DeleteAsync(user.Id, paid.Id, default)).IsSuccess.Should().BeTrue();
        db.ChangeTracker.Clear();
        (await service.ExecuteNowAsync(user.Id, rule.Id, default)).IsSuccess.Should().BeTrue();

        (await db.Transactions.SingleAsync()).DueDate.Should().Be(Today);
    }

    [Fact]
    public async Task AnUnresolvedConflict_IsA409WithAReason()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider(),
            Response = { Body = new MemoryStream() }
        };

        (await new ConcurrencyExceptionHandler().TryHandleAsync(context, new DbUpdateConcurrencyException(), default)).Should().BeTrue();
        (await new ConcurrencyExceptionHandler().TryHandleAsync(context, new InvalidOperationException(), default)).Should().BeFalse();

        context.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _file, _file + "-wal", _file + "-shm" })
            File.Delete(file);
    }
}
