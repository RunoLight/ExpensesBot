using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Worker.Tests;

public sealed class NotificationLedgerTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 18, 17, 5, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public NotificationLedgerTests()
    {
        _connection.Open();
        using var db = CreateContext();
        db.Database.Migrate();
    }

    private ExpensesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<ExpensesDbContext>().UseSqlite(_connection).Options);

    private static OutboxMessage Message(long userId, DateTime nowUtc) =>
        OutboxMessage.Create(userId, OutboxKind.DailyReminder, "text", nowUtc);

    private async Task<long> AddUserAsync(long telegramUserId)
    {
        await using var db = CreateContext();
        var user = UserFactory.Create(telegramUserId, "Test");
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task MarkedNotification_IsRememberedAcrossContexts()
    {
        var userId = await AddUserAsync(1);
        var today = NotificationLedger.DateKey(Now);

        await using (var db = CreateContext())
            await new NotificationLedger(db).EnqueueOnceAsync(userId, NotificationKind.DailyReminder, today, Message(userId, Now), default);

        // A new context = what the Worker sees after a restart.
        await using var restarted = CreateContext();
        var ledger = new NotificationLedger(restarted);

        (await ledger.WasSentAsync(userId, NotificationKind.DailyReminder, today, default)).Should().BeTrue();
        (await ledger.WasSentAsync(userId, NotificationKind.WeeklyReport, today, default)).Should().BeFalse();
        (await ledger.WasSentAsync(userId, NotificationKind.DailyReminder, NotificationLedger.DateKey(Now.AddDays(1)), default))
            .Should().BeFalse("tomorrow's reminder hasn't been sent yet");
    }

    [Fact]
    public async Task QueueingTwice_QueuesOneMessage()
    {
        var userId = await AddUserAsync(1);
        var key = NotificationLedger.BudgetKey(42);

        await using var db = CreateContext();
        var ledger = new NotificationLedger(db);

        await ledger.EnqueueOnceAsync(userId, NotificationKind.BudgetAlert, key, Message(userId, Now), default);
        var again = () => ledger.EnqueueOnceAsync(userId, NotificationKind.BudgetAlert, key, Message(userId, Now), default);

        (await again()).Should().BeFalse();
        (await db.NotificationLogs.CountAsync()).Should().Be(1);
        (await db.OutboxMessages.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Entries_ArePerUser()
    {
        var first = await AddUserAsync(1);
        var second = await AddUserAsync(2);
        var today = NotificationLedger.DateKey(Now);

        await using var db = CreateContext();
        var ledger = new NotificationLedger(db);
        await ledger.EnqueueOnceAsync(first, NotificationKind.DailyReminder, today, Message(first, Now), default);

        (await ledger.WasSentAsync(second, NotificationKind.DailyReminder, today, default)).Should().BeFalse();
    }

    [Fact]
    public async Task Prune_RemovesOldRemindersButKeepsBudgetAlerts()
    {
        var userId = await AddUserAsync(1);
        var old = Now.AddDays(-45);

        await using var db = CreateContext();
        var ledger = new NotificationLedger(db);
        await ledger.EnqueueOnceAsync(userId, NotificationKind.DailyReminder, NotificationLedger.DateKey(old), Message(userId, old), default);
        await ledger.EnqueueOnceAsync(userId, NotificationKind.BudgetAlert, NotificationLedger.BudgetKey(7), Message(userId, old), default);
        await ledger.EnqueueOnceAsync(userId, NotificationKind.DailyReminder, NotificationLedger.DateKey(Now), Message(userId, Now), default);

        var deleted = await ledger.PruneAsync(Now, default);

        deleted.Should().Be(1);
        (await db.NotificationLogs.Select(x => x.Kind).ToListAsync())
            .Should().BeEquivalentTo(new[] { NotificationKind.BudgetAlert, NotificationKind.DailyReminder });
    }

    [Theory]
    [InlineData(403, true)]
    [InlineData(400, true)]
    [InlineData(429, false)]
    [InlineData(500, false)]
    [InlineData(502, false)]
    public void IsPermanentFailure_RetriesOnlyTransientErrors(int status, bool permanent)
    {
        TelegramSender.IsPermanentFailure(status).Should().Be(permanent);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task WalletDigest_ListsOtherMembersEntriesOnce_ForThoseWhoChoseIt()
    {
        var readerId = await AddUserAsync(1);
        var authorId = await AddUserAsync(2);
        var eachId = await AddUserAsync(3);
        var today = Now.Date;

        await using (var db = CreateContext())
        {
            var wallet = new Wallet { Name = "Семья", InviteCode = "ABCD2345", CreatedAtUtc = Now };
            wallet.Members.AddRange([
                new WalletMember { UserId = readerId, Role = WalletRole.Owner, JoinedAtUtc = Now },
                new WalletMember { UserId = authorId, JoinedAtUtc = Now },
                new WalletMember { UserId = eachId, JoinedAtUtc = Now }]);
            db.Wallets.Add(wallet);
            await db.SaveChangesAsync();

            await db.Users.Where(u => u.Id == readerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.WalletAlerts, WalletAlertMode.Digest));
            db.Transactions.AddRange(
                new Transaction { UserId = authorId, WalletId = wallet.Id, AmountMinor = 150_000, Currency = "AMD", Note = "Продукты", CreatedAtUtc = Now.AddHours(-2), OccurredAtUtc = Now.AddHours(-2) },
                new Transaction { UserId = readerId, WalletId = wallet.Id, AmountMinor = 9_900, Currency = "AMD", Note = "Своё", CreatedAtUtc = Now.AddHours(-1), OccurredAtUtc = Now.AddHours(-1) },
                new Transaction { UserId = authorId, WalletId = wallet.Id, AmountMinor = 7_000, Currency = "AMD", Note = "Вчера", CreatedAtUtc = Now.AddDays(-1), OccurredAtUtc = Now.AddDays(-1) });
            await db.SaveChangesAsync();
        }

        for (var run = 0; run < 2; run++)
        {
            await using var db = CreateContext();
            await ExpensesBot.Worker.Worker.QueueWalletDigestsAsync(db, new NotificationLedger(db), today, today.AddDays(1), Now, default);
        }

        await using (var db = CreateContext())
        {
            var digest = await db.OutboxMessages.SingleAsync();
            digest.UserId.Should().Be(readerId, "only the member who chose the digest gets one, once");
            digest.Kind.Should().Be(OutboxKind.WalletDigest);
            digest.Text.Should().Contain("Семья").And.Contain("Продукты").And.Contain("1,500.00 AMD")
                .And.NotContain("Своё", "the reader's own entries aren't news").And.NotContain("Вчера");
        }
    }
    [Fact]
    public async Task ReserveReminder_GoesOncePerDueDate_ToEveryWalletMember()
    {
        var ownerId = await AddUserAsync(1);
        var partnerId = await AddUserAsync(2);
        var today = DateOnly.FromDateTime(Now);

        await using (var db = CreateContext())
        {
            var wallet = new Wallet { Name = "Семья", InviteCode = "ABCD2345", CreatedAtUtc = Now };
            wallet.Members.AddRange([
                new WalletMember { UserId = ownerId, Role = WalletRole.Owner, JoinedAtUtc = Now },
                new WalletMember { UserId = partnerId, JoinedAtUtc = Now }]);
            db.Wallets.Add(wallet);
            await db.SaveChangesAsync();

            db.Reserves.AddRange(
                new Reserve { UserId = ownerId, WalletId = wallet.Id, Name = "Страховка", AmountMinor = 12_000_000, Currency = "AMD",
                              IntervalMonths = 12, NextDueDate = today.AddDays(20), SavedMinor = 9_000_000, CreatedAtUtc = Now },
                new Reserve { UserId = ownerId, Name = "Later", AmountMinor = 100, Currency = "AMD",
                              IntervalMonths = 12, NextDueDate = today.AddDays(60), CreatedAtUtc = Now });
            await db.SaveChangesAsync();
        }

        for (var run = 0; run < 2; run++)
        {
            await using var db = CreateContext();
            await ExpensesBot.Worker.Worker.QueueReserveRemindersAsync(db, Now, default);
        }

        await using (var db = CreateContext())
        {
            var messages = await db.OutboxMessages.ToListAsync();
            messages.Select(m => m.UserId).Should().BeEquivalentTo([ownerId, partnerId], "both members, once each");
            messages.Should().OnlyContain(m => m.Kind == OutboxKind.ReserveReminder);
            messages[0].Text.Should().Contain("Страховка").And.Contain("20").And.Contain("30,000.00 AMD");

            // Paid and moved a year on: the next due date is reminded about again in time.
            var reserve = await db.Reserves.SingleAsync(r => r.Name == "Страховка");
            reserve.RemindedForDate.Should().Be(today.AddDays(20));
        }
    }
    [Fact]
    public async Task Holdings_FollowTheExchange_AndHearOfTheNextDividend()
    {
        var userId = await AddUserAsync(1);
        var today = DateOnly.FromDateTime(Now);

        await using (var db = CreateContext())
        {
            db.Assets.Add(new Asset
            {
                UserId = userId, Name = "Сбер", Kind = AssetKind.Investment, Currency = "RUB", Ticker = "SBER", Quantity = 100,
                CostMinor = 25_000_00, CreatedAtUtc = Now,
                Valuations = [new AssetValuation { Date = today.AddDays(-3), ValueMinor = 28_000_00 }]
            });
            await db.SaveChangesAsync();
        }

        using var http = new HttpClient(new ExchangeStub(today.AddDays(5)));
        await using (var db = CreateContext())
            (await SecurityQuoteService.RefreshAsync(db, http, Now, default)).Should().Be(1);

        for (var run = 0; run < 2; run++)
        {
            await using var db = CreateContext();
            await SecurityQuoteService.QueuePayoutRemindersAsync(db, new NotificationLedger(db), Now, default);
        }

        await using (var db = CreateContext())
        {
            var valuation = await db.AssetValuations.SingleAsync(v => v.Date == today);
            valuation.ValueMinor.Should().Be(31_050_00, "100 units at 310.50");

            var message = await db.OutboxMessages.SingleAsync();
            message.Kind.Should().Be(OutboxKind.PayoutReminder);
            message.Text.Should().Contain("SBER").And.Contain("3,650.00 RUB");
        }
    }

    /// <summary>SBER at 310.50 with a dividend of 36.50 on the given day.</summary>
    private sealed class ExchangeStub(DateOnly dividendDate) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            var json = url.Contains("/boards/TQBR/")
                ? """{"securities": {"columns": ["SECID", "SHORTNAME", "CURRENCYID"], "data": [["SBER", "Сбербанк", "SUR"]]}, "marketdata": {"columns": ["LAST"], "data": [[310.5]]}}"""
                : url.Contains("dividends")
                    ? $$$"""{"dividends": {"columns": ["registryclosedate", "value", "currencyid"], "data": [["{{{dividendDate:yyyy-MM-dd}}}", 36.5, "RUB"]]}}"""
                    : """{"boards": {"columns": ["boardid", "market", "engine", "is_primary", "is_traded"], "data": [["TQBR", "shares", "stock", 1, 1]]}}""";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
