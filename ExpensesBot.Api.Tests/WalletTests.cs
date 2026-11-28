using System.Net;
using System.Net.Http.Json;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Budgets;
using ExpensesBot.Api.Contracts.Goals;
using ExpensesBot.Api.Contracts.Profile;
using ExpensesBot.Api.Contracts.RecurringTransactions;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Api.Contracts.Wallets;
using ExpensesBot.Api.Services;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.Api.Tests;

public class WalletServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private WalletService CreateService(ExpensesDbContext db) =>
        new(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));

    [Fact]
    public async Task Create_MakesTheCallerOwner_WithAnInviteCode()
    {
        var owner = await _database.AddUserAsync(1);
        await using var db = _database.CreateContext();

        var wallet = (await CreateService(db).CreateAsync(owner.Id, new CreateWalletRequest("  Семья  "), default)).Value!;

        wallet.Name.Should().Be("Семья");
        wallet.Role.Should().Be("Owner");
        wallet.MemberCount.Should().Be(1);
        WalletInvites.Normalize(wallet.InviteCode).Should().Be(wallet.InviteCode);
    }

    [Fact]
    public async Task Join_WithCode_IsCaseInsensitiveAndIdempotent()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;

        var joined = await service.JoinAsync(member.Id, new JoinWalletRequest(" " + wallet.InviteCode!.ToLowerInvariant()), default);
        var again = await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode), default);

        joined.Value!.Role.Should().Be("Member");
        joined.Value.InviteCode.Should().BeNull("only the owner sees the invite code");
        again.IsSuccess.Should().BeTrue();
        (await db.WalletMembers.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Join_UnknownCode_IsNotFound()
    {
        var user = await _database.AddUserAsync(1);
        await using var db = _database.CreateContext();

        var result = await CreateService(db).JoinAsync(user.Id, new JoinWalletRequest("ZZZZ2222"), default);

        result.Error!.Kind.Should().Be(ErrorKind.NotFound);
    }

    [Fact]
    public async Task Members_CannotManage_AndStrangersCannotSee()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        var stranger = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode), default);

        (await service.RegenerateInviteAsync(member.Id, wallet.Id, default)).Error!.Kind.Should().Be(ErrorKind.Forbidden);
        (await service.RemoveMemberAsync(member.Id, wallet.Id, owner.Id, default)).Error!.Kind.Should().Be(ErrorKind.Forbidden);
        (await service.GetAsync(stranger.Id, wallet.Id, default)).Error!.Kind.Should().Be(ErrorKind.NotFound);
        (await service.GetTransactionsAsync(stranger.Id, wallet.Id, 50, 0, default)).Error!.Kind.Should().Be(ErrorKind.NotFound);
        (await service.LeaveAsync(owner.Id, wallet.Id, default)).Error!.Kind.Should().Be(ErrorKind.Conflict);
    }

    [Fact]
    public async Task OnlyMembers_CanRecordIntoTheWallet()
    {
        var owner = await _database.AddUserAsync(1);
        var stranger = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var wallet = (await CreateService(db).CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        var transactions = new TransactionService(db, TimeProvider.System);

        var own = await transactions.CreateAsync(owner.Id,
            new CreateTransactionRequest(1_000, "AMD", null, null, "Хлеб", WalletId: wallet.Id), default);
        var foreign = await transactions.CreateAsync(stranger.Id,
            new CreateTransactionRequest(1_000, "AMD", null, null, "Чужое", WalletId: wallet.Id), default);

        own.Value!.WalletId.Should().Be(wallet.Id);
        foreign.Error!.Kind.Should().Be(ErrorKind.Validation);
    }

    [Fact]
    public async Task RecordingIntoTheWallet_QueuesAMessageForTheOtherMembers_InTheirLanguage()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2, Languages.Russian);
        var englishMember = await _database.AddUserAsync(3, Languages.English);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        await service.JoinAsync(englishMember.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        await new TransactionService(db, TimeProvider.System).CreateAsync(owner.Id,
            new CreateTransactionRequest(150_000, "AMD", null, null, "Продукты", WalletId: wallet.Id), default);
        await new TransactionService(db, TimeProvider.System).CreateAsync(owner.Id,
            new CreateTransactionRequest(500, "AMD", null, null, "Личное"), default);

        var messages = await db.OutboxMessages.ToListAsync();
        messages.Select(m => m.UserId).Should().BeEquivalentTo(new[] { member.Id, englishMember.Id },
            "the author doesn't need to hear about their own entry");
        messages.Should().OnlyContain(m => m.Kind == OutboxKind.WalletTransaction);

        messages.Single(m => m.UserId == englishMember.Id).Text.Should().Contain("wallet “Семья”").And.Contain("1,500.00 AMD");
        var message = messages.Single(m => m.UserId == member.Id);
        message.Text.Should().Contain("Семья").And.Contain("1 500,00 AMD").And.Contain("Продукты");
    }

    [Fact]
    public async Task Summary_SplitsSpendingByMember_InOneCurrency()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode), default);

        await _database.AddAsync(
            new Data.Entities.Transaction { UserId = owner.Id, WalletId = wallet.Id, AmountMinor = 30_000, Currency = "AMD", OccurredAtUtc = Now.AddDays(-1) },
            new Data.Entities.Transaction { UserId = member.Id, WalletId = wallet.Id, AmountMinor = 10_000, Currency = "AMD", OccurredAtUtc = Now.AddDays(-2) },
            new Data.Entities.Transaction { UserId = member.Id, WalletId = wallet.Id, AmountMinor = 50_000, Currency = "AMD", Type = Data.Entities.TransactionType.Income, OccurredAtUtc = Now.AddDays(-2) },
            new Data.Entities.Transaction { UserId = member.Id, AmountMinor = 99_000, Currency = "AMD", OccurredAtUtc = Now.AddDays(-2) }); // personal

        var summary = (await service.GetSummaryAsync(owner.Id, wallet.Id, "AMD", "month", default)).Value!;

        summary.TotalExpenseMinor.Should().Be(40_000, "personal transactions are not part of the wallet");
        summary.TotalIncomeMinor.Should().Be(50_000);
        summary.ByMember.Should().HaveCount(2);
        summary.ByMember.Single(x => x.UserId == owner.Id).ExpenseMinor.Should().Be(30_000);
        summary.ByMember.Single(x => x.UserId == member.Id).ExpenseMinor.Should().Be(10_000);
    }

    [Fact]
    public async Task Leaving_TurnsTheMembersWalletTransactionsPersonal()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode), default);
        await _database.AddAsync(
            new Data.Entities.Transaction { UserId = member.Id, WalletId = wallet.Id, AmountMinor = 5_000, Currency = "AMD" },
            new Data.Entities.Transaction { UserId = owner.Id, WalletId = wallet.Id, AmountMinor = 7_000, Currency = "AMD" });

        (await service.LeaveAsync(member.Id, wallet.Id, default)).IsSuccess.Should().BeTrue();

        (await db.Transactions.Where(t => t.UserId == member.Id).Select(t => t.WalletId).SingleAsync()).Should().BeNull();
        (await db.Transactions.Where(t => t.UserId == owner.Id).Select(t => t.WalletId).SingleAsync()).Should().Be(wallet.Id);
        (await service.GetAllAsync(member.Id, default)).Should().BeEmpty();
    }

    [Fact]
    public async Task WalletView_ShowsEveryMembersEntries_OnlyToMembers()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        var stranger = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(100_000, "AMD", null, null, "Продукты", WalletId: wallet.Id), default);
        await transactions.CreateAsync(member.Id, new CreateTransactionRequest(50_000, "AMD", null, null, "Хлеб", WalletId: wallet.Id), default);
        await transactions.CreateAsync(member.Id, new CreateTransactionRequest(7_000, "AMD", null, null, "Личное"), default);

        var page = (await transactions.GetPageAsync(owner.Id, new TransactionQuery(), 50, 0, default, walletId: wallet.Id))!;
        page.Select(t => t.Note).Should().BeEquivalentTo(["Продукты", "Хлеб"], "a member's personal entry stays private");
        page.Single(t => t.Note == "Хлеб").AuthorId.Should().Be(member.Id);

        var summaries = new SummaryService(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));
        var summary = await summaries.GetAsync(owner.Id, "all", "AMD", null, null, default, wallet.Id);
        summary!.TotalExpenseMinor.Should().Be(150_000);

        (await transactions.GetPageAsync(stranger.Id, new TransactionQuery(), 50, 0, default, walletId: wallet.Id)).Should().BeNull();
        (await summaries.GetAsync(stranger.Id, "all", "AMD", null, null, default, wallet.Id)).Should().BeNull();
    }

    [Fact]
    public async Task MembersWhoChoseTheDigestOrSilence_GetNoMessagePerEntry()
    {
        var owner = await _database.AddUserAsync(1);
        var digest = await _database.AddUserAsync(2);
        var off = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(digest.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        await service.JoinAsync(off.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var profiles = new ProfileService(db);
        (await profiles.SetWalletAlertsAsync(digest.Id, new("digest"), default)).IsSuccess.Should().BeTrue();
        (await profiles.SetWalletAlertsAsync(off.Id, new("OFF"), default)).IsSuccess.Should().BeTrue();
        (await profiles.SetWalletAlertsAsync(off.Id, new("sometimes"), default)).Error!.Kind.Should().Be(ErrorKind.Validation);

        await new TransactionService(db, TimeProvider.System).CreateAsync(owner.Id,
            new CreateTransactionRequest(150_000, "AMD", null, null, "Продукты", WalletId: wallet.Id), default);

        (await db.OutboxMessages.CountAsync()).Should().Be(0);
        (await profiles.GetAsync(digest.Id, default)).Value!.WalletAlerts.Should().Be("digest");
    }

    [Fact]
    public async Task Editing_MovesATransactionBetweenPersonalAndAWallet()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        var stranger = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        var strangers = (await service.CreateAsync(stranger.Id, new CreateWalletRequest("Чужой"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        var created = (await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(5_000, "AMD", null, null, "Кофе"), default)).Value!;
        UpdateTransactionRequest Edit(long? walletId) => new(5_000, "AMD", null, "Кофе", WalletId: walletId);

        (await transactions.UpdateAsync(owner.Id, created.Id, Edit(wallet.Id), default)).Value!.WalletId.Should().Be(wallet.Id);
        (await db.OutboxMessages.CountAsync(m => m.UserId == member.Id)).Should().Be(1, "moving it in tells the others");

        (await transactions.UpdateAsync(owner.Id, created.Id, Edit(null), default)).Value!.WalletId.Should().Be(wallet.Id, "no wallet in the request leaves it");
        (await transactions.UpdateAsync(owner.Id, created.Id, Edit(strangers.Id), default)).Error!.Kind.Should().Be(ErrorKind.Validation);
        (await transactions.UpdateAsync(owner.Id, created.Id, Edit(0), default)).Value!.WalletId.Should().BeNull("0 means personal");
        (await db.OutboxMessages.CountAsync(m => m.UserId == member.Id)).Should().Be(1);
    }

    private static async Task<long> CategoryAsync(ExpensesDbContext db, long userId, string name, long? walletId = null)
    {
        var category = new Category { UserId = userId, WalletId = walletId, Name = name, Icon = "🛒" };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    [Fact]
    public async Task Wallet_HasOneSetOfCategories_ThatEveryMemberRecordsInto()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var ownerFood = await CategoryAsync(db, owner.Id, "Продукты");
        var memberFood = await CategoryAsync(db, member.Id, "продукты");
        var memberPets = await CategoryAsync(db, member.Id, "Кот");

        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var categories = new CategoryService(db);
        var shared = (await categories.GetAllAsync(member.Id, default)).Where(c => c.WalletId == wallet.Id).ToList();
        shared.Select(c => c.Name).Should().Contain("Продукты", "the wallet starts with the creator's categories");

        // Older clients and the bot may still send a personal category: it follows by name.
        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        var fromOwner = (await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(100_000, "AMD", ownerFood, null, null, WalletId: wallet.Id), default)).Value!;
        var fromMember = (await transactions.CreateAsync(member.Id, new CreateTransactionRequest(50_000, "AMD", memberFood, null, null, WalletId: wallet.Id), default)).Value!;
        var pets = (await transactions.CreateAsync(member.Id, new CreateTransactionRequest(9_000, "AMD", memberPets, null, null, WalletId: wallet.Id), default)).Value!;

        var walletFood = shared.Single(c => c.Name == "Продукты").Id;
        fromOwner.CategoryId.Should().Be(walletFood);
        fromMember.CategoryId.Should().Be(walletFood, "the same name, whoever recorded it");
        (await db.Categories.SingleAsync(c => c.Id == pets.CategoryId)).WalletId.Should().Be(wallet.Id, "a missing one is added to the wallet");

        var summaries = new SummaryService(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));
        var summary = (await summaries.GetAsync(owner.Id, "all", "AMD", null, null, default, wallet.Id))!;
        summary.ByCategory.Single(c => c.CategoryId == walletFood).TotalAmountMinor.Should().Be(150_000);

        (await categories.UpdateAsync(member.Id, walletFood, new("Еда", null), default)).IsSuccess.Should().BeTrue("any member edits the wallet's categories");
    }

    [Fact]
    public async Task Leaving_MovesTheMembersEntriesBackToTheirOwnCategories()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        await CategoryAsync(db, owner.Id, "Кафе");
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        var cafe = await db.Categories.Where(c => c.WalletId == wallet.Id && c.Name == "Кафе").Select(c => c.Id).SingleAsync();

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        var entry = (await transactions.CreateAsync(member.Id, new CreateTransactionRequest(5_000, "AMD", cafe, null, null, WalletId: wallet.Id), default)).Value!;

        await service.LeaveAsync(member.Id, wallet.Id, default);

        var moved = await db.Transactions.Include(t => t.Category).AsNoTracking().SingleAsync(t => t.Id == entry.Id);
        moved.WalletId.Should().BeNull();
        moved.Category!.Name.Should().Be("Кафе");
        moved.Category.UserId.Should().Be(member.Id);
        moved.Category.WalletId.Should().BeNull();
    }

    [Fact]
    public async Task DeletingTheWallet_KeepsEveryMembersEntriesCategorised()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        await CategoryAsync(db, owner.Id, "Кафе");
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        var cafe = await db.Categories.Where(c => c.WalletId == wallet.Id && c.Name == "Кафе").Select(c => c.Id).SingleAsync();
        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(5_000, "AMD", cafe, null, null, WalletId: wallet.Id), default);
        await transactions.CreateAsync(member.Id, new CreateTransactionRequest(7_000, "AMD", cafe, null, null, WalletId: wallet.Id), default);

        (await service.DeleteAsync(owner.Id, wallet.Id, default)).IsSuccess.Should().BeTrue();

        var entries = await db.Transactions.Include(t => t.Category).AsNoTracking().ToListAsync();
        entries.Should().HaveCount(2).And.OnlyContain(t => t.WalletId == null && t.Category != null && t.Category.UserId == t.UserId);
        (await db.Categories.AnyAsync(c => c.WalletId != null)).Should().BeFalse();
    }

    [Fact]
    public async Task WalletBudgetsGoalsAndRules_AreTheFamilys()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        var stranger = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        await CategoryAsync(db, owner.Id, "Продукты");
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        var food = await db.Categories.Where(c => c.WalletId == wallet.Id && c.Name == "Продукты").Select(c => c.Id).SingleAsync();

        var clock = new FixedTimeProvider(Now);
        var budgets = new BudgetService(db, clock);
        var budget = (await budgets.CreateAsync(owner.Id,
            new CreateBudgetRequest(200_000, "AMD", food, Now.AddDays(-10), Now.AddDays(10), wallet.Id), default)).Value!;

        var transactions = new TransactionService(db, clock);
        await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(100_000, "AMD", food, null, null, WalletId: wallet.Id), default);
        await transactions.CreateAsync(member.Id, new CreateTransactionRequest(60_000, "AMD", food, null, null, WalletId: wallet.Id), default);

        var seenByMember = (await budgets.GetActiveAsync(member.Id, default)).Single(b => b.Id == budget.Id);
        seenByMember.WalletId.Should().Be(wallet.Id);
        seenByMember.SpentAmountMinor.Should().Be(160_000, "everyone's expenses in the wallet count");
        (await budgets.UpdateAsync(member.Id, budget.Id, new UpdateBudgetRequest(300_000, "AMD", food, Now.AddDays(-10), Now.AddDays(10)), default))
            .IsSuccess.Should().BeTrue("any member may change it");
        (await budgets.GetActiveAsync(stranger.Id, default)).Should().BeEmpty();

        var goals = new GoalService(db, clock);
        var goal = (await goals.CreateAsync(owner.Id, new CreateGoalRequest("Отпуск", 1_000_000, "AMD", null, null, wallet.Id), default)).Value!;
        await goals.ContributeAsync(owner.Id, goal.Id, new(100_000), default);
        await goals.ContributeAsync(member.Id, goal.Id, new(50_000), default);
        (await goals.GetAllAsync(member.Id, default)).Single(g => g.Id == goal.Id).SavedAmountMinor.Should().Be(150_000);
        (await db.Transactions.CountAsync(t => t.WalletId == wallet.Id && t.Type == ExpensesBot.Data.Entities.TransactionType.Income)).Should().Be(2);

        var rules = new RecurringTransactionService(db, clock);
        var rule = (await rules.CreateAsync(member.Id,
            new CreateRecurringTransactionRequest(25_000, "AMD", food, "Доставка", "Monthly", null, WalletId: wallet.Id), default)).Value!;
        (await rules.ExecuteNowAsync(owner.Id, rule.Id, default)).Value!.WalletId.Should().Be(wallet.Id);

        await service.LeaveAsync(member.Id, wallet.Id, default);

        var personalRule = await db.RecurringTransactions.Include(r => r.Category).AsNoTracking().SingleAsync(r => r.Id == rule.Id);
        personalRule.WalletId.Should().BeNull("a rule of someone who left records for them alone");
        personalRule.Category!.WalletId.Should().BeNull();
        personalRule.Category.Name.Should().Be("Продукты");
    }

    [Fact]
    public async Task Members_FixEachOthersEntries_OnlyWhenTheOwnerAllows()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);
        wallet.MembersEditAll.Should().BeTrue("a family fixes each other's typos by default");

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        var entry = (await transactions.CreateAsync(owner.Id, new CreateTransactionRequest(5_000, "AMD", null, null, "Кофе", WalletId: wallet.Id), default)).Value!;

        var fixedByMember = await transactions.UpdateAsync(member.Id, entry.Id,
            new UpdateTransactionRequest(4_500, "AMD", null, "Кофе с собой", WalletId: 0), default);
        fixedByMember.Value!.Note.Should().Be("Кофе с собой");
        fixedByMember.Value.WalletId.Should().Be(wallet.Id, "only the author moves an entry out of the wallet");
        fixedByMember.Value.AuthorId.Should().Be(owner.Id);

        (await service.UpdateSettingsAsync(member.Id, wallet.Id, new WalletSettingsRequest(false), default)).Error!.Kind
            .Should().Be(ErrorKind.Forbidden);
        (await service.UpdateSettingsAsync(owner.Id, wallet.Id, new WalletSettingsRequest(false), default)).Value!.MembersEditAll
            .Should().BeFalse();

        (await transactions.UpdateAsync(member.Id, entry.Id, new UpdateTransactionRequest(1, "AMD", null, "x"), default)).Error!.Kind
            .Should().Be(ErrorKind.NotFound);
        (await transactions.DeleteAsync(member.Id, entry.Id, default)).Error!.Kind.Should().Be(ErrorKind.NotFound);
        (await transactions.DeleteAsync(owner.Id, entry.Id, default)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task OldWallets_GetCategoriesOnce()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var ownerFood = await CategoryAsync(db, owner.Id, "Продукты");
        var memberFood = await CategoryAsync(db, member.Id, "Продукты");
        var wallet = new Wallet { Name = "Семья", InviteCode = "ABCD2345", CreatedAtUtc = Now };
        wallet.Members.AddRange([
            new WalletMember { UserId = owner.Id, Role = WalletRole.Owner, JoinedAtUtc = Now },
            new WalletMember { UserId = member.Id, JoinedAtUtc = Now }]);
        db.Wallets.Add(wallet);
        await db.SaveChangesAsync();
        db.Transactions.AddRange(
            new Transaction { UserId = owner.Id, WalletId = wallet.Id, CategoryId = ownerFood, AmountMinor = 1, Currency = "AMD" },
            new Transaction { UserId = member.Id, WalletId = wallet.Id, CategoryId = memberFood, AmountMinor = 2, Currency = "AMD" });
        await db.SaveChangesAsync();

        (await WalletBooks.UpgradeWalletsAsync(db, default)).Should().Be(1);
        (await WalletBooks.UpgradeWalletsAsync(db, default)).Should().Be(0, "running it again changes nothing");

        var categoryIds = await db.Transactions.Select(t => t.CategoryId).Distinct().ToListAsync();
        categoryIds.Should().ContainSingle();
        (await db.Categories.SingleAsync(c => c.Id == categoryIds[0])).WalletId.Should().Be(wallet.Id);
    }

    [Fact]
    public async Task FirstWallet_BecomesTheDefault_ForTheCreatorAndForWhoeverJoins()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);

        var family = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.CreateAsync(owner.Id, new CreateWalletRequest("Поездка"), default);
        await service.JoinAsync(member.Id, new JoinWalletRequest(family.InviteCode!), default);

        (await DefaultWallet.ResolveAsync(db, owner.Id, WalletChoice.Default, default)).Should().Be(family.Id, "a second wallet doesn't take over");
        (await DefaultWallet.ResolveAsync(db, member.Id, WalletChoice.Default, default)).Should().Be(family.Id);
        (await DefaultWallet.ResolveAsync(db, member.Id, WalletChoice.Personal, default)).Should().BeNull();
    }

    [Fact]
    public async Task Leaving_TheDefaultWallet_MakesNewEntriesPersonalAgain()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        await service.LeaveAsync(member.Id, wallet.Id, default);

        (await db.Users.AsNoTracking().SingleAsync(u => u.Id == member.Id)).DefaultWalletId.Should().BeNull();
        (await DefaultWallet.ResolveAsync(db, member.Id, WalletChoice.Shared, default)).Should().BeNull("there's no wallet left to share into");
    }

    [Fact]
    public async Task Default_CanOnlyBeAWalletTheUserBelongsTo()
    {
        var owner = await _database.AddUserAsync(1);
        var stranger = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var wallet = (await CreateService(db).CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;

        (await DefaultWallet.SetAsync(db, stranger.Id, wallet.Id, default)).Should().BeFalse();
        (await DefaultWallet.SetAsync(db, owner.Id, null, default)).Should().BeTrue();
        (await DefaultWallet.ResolveAsync(db, owner.Id, WalletChoice.Default, default)).Should().BeNull();
        (await DefaultWallet.ResolveAsync(db, owner.Id, WalletChoice.Shared, default)).Should().Be(wallet.Id, "\"shared\" still finds a wallet");
    }

    [Fact]
    public async Task Split_CountsWhoOwesWhom_ByShares_AndSettlementsEvenItOut()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var service = CreateService(db);
        var wallet = (await service.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await service.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        (await service.UpdateSplitAsync(member.Id, wallet.Id, new WalletSplitSettingsRequest(true), default)).Error!.Kind
            .Should().Be(ErrorKind.Forbidden, "only the owner decides");
        var enabled = (await service.UpdateSplitAsync(owner.Id, wallet.Id, new WalletSplitSettingsRequest(true), default)).Value!;
        enabled.Since.Should().Be(DateOnly.FromDateTime(Now));

        db.Transactions.AddRange(
            new Transaction { UserId = owner.Id, WalletId = wallet.Id, Type = ExpensesBot.Data.Entities.TransactionType.Expense, AmountMinor = 10_000_00, Currency = "AMD", OccurredAtUtc = Now },
            new Transaction { UserId = member.Id, WalletId = wallet.Id, Type = ExpensesBot.Data.Entities.TransactionType.Expense, AmountMinor = 4_000_00, Currency = "AMD", OccurredAtUtc = Now },
            new Transaction { UserId = member.Id, WalletId = wallet.Id, Type = ExpensesBot.Data.Entities.TransactionType.Income, AmountMinor = 99_000_00, Currency = "AMD", OccurredAtUtc = Now },
            new Transaction { UserId = owner.Id, WalletId = wallet.Id, Type = ExpensesBot.Data.Entities.TransactionType.Expense, AmountMinor = 50_000_00, Currency = "AMD", OccurredAtUtc = Now.AddDays(-3) });
        await db.SaveChangesAsync();

        var split = (await service.GetSplitAsync(owner.Id, wallet.Id, "AMD", default)).Value!;
        split.TotalMinor.Should().Be(14_000_00, "income and spending before the start aren't split");
        split.Members.Single(m => m.IsYou).BalanceMinor.Should().Be(3_000_00);
        split.ToSettle.Should().ContainSingle().Which.Should().Be(new WalletSplitPaymentResponse(member.Id, "User 2", owner.Id, "User 1", 3_000_00));

        // 60/40: the owner's part is 8 400, so the member owes 1 600.
        await service.UpdateSplitAsync(owner.Id, wallet.Id, new WalletSplitSettingsRequest(true, new() { [owner.Id] = 3, [member.Id] = 2 }), default);
        (await service.GetSplitAsync(member.Id, wallet.Id, "AMD", default)).Value!.ToSettle.Single().AmountMinor.Should().Be(1_600_00);

        (await service.SettleAsync(member.Id, wallet.Id, new WalletSettlementRequest(owner.Id, 1_600_00, "AMD"), default)).Value!
            .ToSettle.Should().BeEmpty();
        (await db.OutboxMessages.SingleAsync(m => m.UserId == owner.Id)).Text.Should().Contain("1,600.00");

        (await service.SettleAsync(member.Id, wallet.Id, new WalletSettlementRequest(member.Id, 1, "AMD"), default)).IsSuccess
            .Should().BeFalse("nobody pays themselves");
    }

    [Fact]
    public void Shares_AddUpToTheTotal_ToTheLastUnit()
    {
        WalletSplit.Shares(100, [1, 1, 1]).Should().Equal(34, 33, 33);
        WalletSplit.Shares(1_000, [3, 2]).Should().Equal(600, 400);
        WalletSplit.Shares(7, [0, 1]).Should().Equal(0, 7);
    }

    [Fact]
    public void ThreePeople_SettleInAtMostTwoPayments()
    {
        var payments = WalletSplit.Simplify([
            new WalletSplit.Member(1, "A", 1, 9_000, 3_000, 0),
            new WalletSplit.Member(2, "B", 1, 0, 3_000, 0),
            new WalletSplit.Member(3, "C", 1, 0, 3_000, 0)]);

        payments.Should().BeEquivalentTo([new WalletSplit.Payment(2, 1, 3_000), new WalletSplit.Payment(3, 1, 3_000)]);
    }

    public void Dispose() => _database.Dispose();
}

public class WalletInvitesTests
{
    [Theory]
    [InlineData("abcd2345", "ABCD2345")]
    [InlineData(" ABCD-2345 ", "ABCD2345")]
    [InlineData("ABCD234", null)]
    [InlineData("ABCD23450", null)]
    [InlineData("ABCD0345", null)] // 0 is not in the alphabet
    [InlineData("АБВГ2345", null)] // Cyrillic
    [InlineData(null, null)]
    public void Normalize_AcceptsOnlyWellFormedCodes(string? input, string? expected)
    {
        WalletInvites.Normalize(input).Should().Be(expected);
    }

    [Fact]
    public void NewCode_IsAlwaysValid()
    {
        for (var i = 0; i < 100; i++)
        {
            var code = WalletInvites.NewCode();
            WalletInvites.Normalize(code).Should().Be(code);
        }
    }
}

public class WalletEndpointsTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    [Fact]
    public async Task SharedWallet_EndToEnd()
    {
        var owner = factory.CreateClientForDevUser(700_001);
        var member = factory.CreateClientForDevUser(700_002);
        var stranger = factory.CreateClientForDevUser(700_003);

        var create = await owner.PostAsJsonAsync("/api/v1/wallets", new { Name = "Семья" });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var wallet = (await create.Content.ReadFromJsonAsync<WalletResponse>())!;

        (await member.PostAsJsonAsync("/api/v1/wallets/join", new { Code = wallet.InviteCode }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var recorded = await member.PostAsJsonAsync("/api/v1/transactions",
            new { AmountMinor = 12_000, Currency = "AMD", Note = "Продукты", Type = 0, WalletId = wallet.Id });
        recorded.StatusCode.Should().Be(HttpStatusCode.Created);
        var transaction = (await recorded.Content.ReadFromJsonAsync<TransactionResponse>())!;

        // The owner sees the member's transaction with its author.
        var shared = await owner.GetFromJsonAsync<List<WalletTransactionResponse>>($"/api/v1/wallets/{wallet.Id}/transactions");
        shared.Should().ContainSingle().Which.IsYours.Should().BeFalse();

        // Strangers don't learn that the wallet exists; members may not manage it.
        (await stranger.GetAsync($"/api/v1/wallets/{wallet.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await member.DeleteAsync($"/api/v1/wallets/{wallet.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Deleting the wallet keeps the member's transaction as a personal one.
        (await owner.DeleteAsync($"/api/v1/wallets/{wallet.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        var kept = await db.Transactions.SingleAsync(t => t.Id == transaction.Id);
        kept.WalletId.Should().BeNull();
        (await db.WalletMembers.AnyAsync(m => m.WalletId == wallet.Id)).Should().BeFalse();
    }
}
