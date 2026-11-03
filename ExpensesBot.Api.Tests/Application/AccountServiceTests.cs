using ExpensesBot.Api.Application;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Accounts;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Api.Contracts.Wallets;
using ExpensesBot.Api.Services;
using ExpensesBot.Api.Tests.Infrastructure;
using ExpensesBot.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Api.Tests.Application;

public class AccountServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 16, 12, 0, 0, DateTimeKind.Utc);
    private readonly TestDatabase _database = new();

    private static AccountService Accounts(ExpensesDbContext db) =>
        new(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));

    private async Task SeedRatesAsync()
    {
        // 1 USD = 400 AMD on 10 October, 380 AMD on the 15th (today's rate).
        await _database.AddAsync([.. SummaryServiceTests.Rates(new DateOnly(2026, 10, 10), 400m), .. SummaryServiceTests.Rates(new DateOnly(2026, 10, 15), 380m)]);
        await using var db = _database.CreateContext();
        await db.ExchangeRates.ExecuteUpdateAsync(s => s.SetProperty(r => r.FetchedAtUtc, Now.AddHours(-1)));
    }

    [Fact]
    public async Task Balance_IsOpeningPlusIncomeMinusExpenses_InTheAccountsCurrency()
    {
        await SeedRatesAsync();
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var accounts = Accounts(db);
        var card = (await accounts.CreateAsync(user.Id, new CreateAccountRequest("Ameria", "card", "AMD", 1_000_000), default)).Value!;

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        await transactions.CreateAsync(user.Id, new CreateTransactionRequest(200_000, "AMD", null, Now, null, AccountId: card.Id), default);
        await transactions.CreateAsync(user.Id, new CreateTransactionRequest(500_000, "AMD", null, Now, null, TransactionType.Income, AccountId: card.Id), default);
        // $10 paid by the dram card on 10 October: 4 000 AMD at that day's rate.
        await transactions.CreateAsync(user.Id, new CreateTransactionRequest(1_000, "USD", null, new DateTime(2026, 10, 10, 9, 0, 0, DateTimeKind.Utc), null, AccountId: card.Id), default);
        await transactions.CreateAsync(user.Id, new CreateTransactionRequest(999_999, "AMD", null, Now, null), default); // no account

        var all = await accounts.GetAllAsync(user.Id, "USD", default);
        var balance = all.Accounts.Single();
        balance.BalanceMinor.Should().Be(1_000_000 - 200_000 + 500_000 - 400_000);
        balance.DisplayBalanceMinor.Should().Be(2_368, "9 000 AMD at today's 380 per dollar");
        all.TotalMinor.Should().Be(2_368);
        all.UsesFallbackRates.Should().BeFalse();
    }

    [Fact]
    public async Task Exchange_MovesTwoAmounts_AndReconcileRecordsTheDifference()
    {
        await SeedRatesAsync();
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var accounts = Accounts(db);
        var dollars = (await accounts.CreateAsync(user.Id, new CreateAccountRequest("Cash $", "cash", "USD", 50_000), default)).Value!;
        var drams = (await accounts.CreateAsync(user.Id, new CreateAccountRequest("Cash ֏", "cash", "AMD"), default)).Value!;

        // $100 exchanged at the booth's 385, not the central bank's rate.
        var exchange = await accounts.CreateTransferAsync(user.Id, new CreateTransferRequest(dollars.Id, drams.Id, 10_000, 3_850_000), default);
        exchange.Value!.ToAmountMinor.Should().Be(3_850_000);

        // Without the received amount: the day's rate.
        var atRate = await accounts.CreateTransferAsync(user.Id, new CreateTransferRequest(dollars.Id, drams.Id, 1_000, OccurredAtUtc: Now), default);
        atRate.Value!.ToAmountMinor.Should().Be(380_000);

        (await accounts.CreateTransferAsync(user.Id, new CreateTransferRequest(drams.Id, drams.Id, 1), default)).Error!.Kind
            .Should().Be(ErrorKind.Validation);

        var balances = (await accounts.GetAllAsync(user.Id, "AMD", default)).Accounts.ToDictionary(a => a.Id, a => a.BalanceMinor);
        balances[dollars.Id].Should().Be(39_000);
        balances[drams.Id].Should().Be(4_230_000);

        var reconciled = await accounts.ReconcileAsync(user.Id, drams.Id, new ReconcileAccountRequest(4_200_000, "lost a note"), default);
        reconciled.Value!.BalanceMinor.Should().Be(4_200_000);
        (await accounts.GetTransfersAsync(user.Id, drams.Id, 50, default)).First().Should()
            .Match<TransferResponse>(t => t.FromAccountId == drams.Id && t.ToAccountId == null && t.FromAmountMinor == 30_000);
    }

    [Fact]
    public async Task WalletAccounts_AreSharedByMembers_AndUnusableForOthers()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        var stranger = await _database.AddUserAsync(3);
        await using var db = _database.CreateContext();
        var wallets = new WalletService(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));
        var wallet = (await wallets.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await wallets.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var accounts = Accounts(db);
        var family = (await accounts.CreateAsync(owner.Id, new CreateAccountRequest("Семейная копилка", "deposit", "AMD", 0, wallet.Id), default)).Value!;
        (await accounts.CreateAsync(stranger.Id, new CreateAccountRequest("x", "cash", "AMD", 0, wallet.Id), default)).Error!.Kind
            .Should().Be(ErrorKind.NotFound);

        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        (await transactions.CreateAsync(member.Id, new CreateTransactionRequest(70_000, "AMD", null, Now, null, TransactionType.Income, AccountId: family.Id), default))
            .IsSuccess.Should().BeTrue();
        (await transactions.CreateAsync(stranger.Id, new CreateTransactionRequest(1, "AMD", null, Now, null, AccountId: family.Id), default)).Error!.Kind
            .Should().Be(ErrorKind.Validation);

        (await accounts.GetAllAsync(member.Id, "AMD", default)).Accounts.Single().BalanceMinor.Should().Be(70_000);
        (await accounts.GetAllAsync(stranger.Id, "AMD", default)).Accounts.Should().BeEmpty();
    }

    [Fact]
    public async Task DeletingAMembersAccount_KeepsTheWalletsAccountsAndBalances()
    {
        var owner = await _database.AddUserAsync(1);
        var member = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var wallets = new WalletService(db, new ExchangeRateProvider(db, new FixedTimeProvider(Now)), new FixedTimeProvider(Now));
        var wallet = (await wallets.CreateAsync(owner.Id, new CreateWalletRequest("Семья"), default)).Value!;
        await wallets.JoinAsync(member.Id, new JoinWalletRequest(wallet.InviteCode!), default);

        var accounts = Accounts(db);
        var cash = (await accounts.CreateAsync(member.Id, new CreateAccountRequest("Наличные", "cash", "AMD", 50_000, wallet.Id), default)).Value!;
        var jar = (await accounts.CreateAsync(owner.Id, new CreateAccountRequest("Копилка", "deposit", "AMD", 0, wallet.Id), default)).Value!;
        await accounts.CreateTransferAsync(member.Id, new CreateTransferRequest(cash.Id, jar.Id, 20_000), default);

        (await new ProfileService(db).DeleteAccountAsync(member.Id, default)).IsSuccess.Should().BeTrue();

        var left = (await accounts.GetAllAsync(owner.Id, "AMD", default)).Accounts;
        left.Single(a => a.Id == cash.Id).BalanceMinor.Should().Be(30_000, "the member's account stays with the family");
        left.Single(a => a.Id == jar.Id).BalanceMinor.Should().Be(20_000, "so does the transfer they made");
    }

    [Fact]
    public async Task DefaultAccount_MustBeAnActiveAccountTheUserCanUse()
    {
        var user = await _database.AddUserAsync(1);
        var stranger = await _database.AddUserAsync(2);
        await using var db = _database.CreateContext();
        var accounts = Accounts(db);
        var card = (await accounts.CreateAsync(user.Id, new CreateAccountRequest("Карта", "card", "AMD"), default)).Value!;
        var old = (await accounts.CreateAsync(user.Id, new CreateAccountRequest("Старая", "card", "AMD"), default)).Value!;
        await accounts.UpdateAsync(user.Id, old.Id, new UpdateAccountRequest("Старая", "card", 0, IsArchived: true), default);

        var profiles = new ProfileService(db);
        (await profiles.SetDefaultAccountAsync(user.Id, new(card.Id), default)).Value.Should().Be(card.Id);
        (await profiles.GetAsync(user.Id, default)).Value!.DefaultAccountId.Should().Be(card.Id);
        (await profiles.SetDefaultAccountAsync(user.Id, new(old.Id), default)).Error!.Kind.Should().Be(ErrorKind.NotFound, "archived");
        (await profiles.SetDefaultAccountAsync(stranger.Id, new(card.Id), default)).Error!.Kind.Should().Be(ErrorKind.NotFound, "someone else's");
        (await profiles.SetDefaultAccountAsync(user.Id, new(null), default)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Editing_ChangesOrClearsTheAccount()
    {
        var user = await _database.AddUserAsync();
        await using var db = _database.CreateContext();
        var card = (await Accounts(db).CreateAsync(user.Id, new CreateAccountRequest("Card", null, "AMD"), default)).Value!;
        var transactions = new TransactionService(db, new FixedTimeProvider(Now));
        var entry = (await transactions.CreateAsync(user.Id, new CreateTransactionRequest(1_000, "AMD", null, Now, "x"), default)).Value!;

        (await transactions.UpdateAsync(user.Id, entry.Id, new UpdateTransactionRequest(1_000, "AMD", null, "x", AccountId: card.Id), default))
            .Value!.AccountId.Should().Be(card.Id);
        (await transactions.UpdateAsync(user.Id, entry.Id, new UpdateTransactionRequest(1_000, "AMD", null, "x"), default))
            .Value!.AccountId.Should().Be(card.Id, "no account in the request keeps it");
        (await transactions.UpdateAsync(user.Id, entry.Id, new UpdateTransactionRequest(1_000, "AMD", null, "x", AccountId: 0), default))
            .Value!.AccountId.Should().BeNull();
    }

    public void Dispose() => _database.Dispose();
}
