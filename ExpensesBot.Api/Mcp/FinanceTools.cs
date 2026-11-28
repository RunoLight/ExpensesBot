using System.ComponentModel;
using ExpensesBot.Api.Application;
using ExpensesBot.Api.Authentication;
using ExpensesBot.Api.Common;
using ExpensesBot.Api.Contracts.Budgets;
using ExpensesBot.Api.Contracts.Capital;
using ExpensesBot.Api.Contracts.Categories;
using ExpensesBot.Api.Contracts.Reconciliation;
using ExpensesBot.Api.Contracts.RecurringTransactions;
using ExpensesBot.Api.Contracts.Reserves;
using ExpensesBot.Api.Contracts.Transactions;
using ExpensesBot.Api.Contracts.Accounts;
using ExpensesBot.Api.Contracts.Capture;
using ExpensesBot.Api.Contracts.Wallets;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace ExpensesBot.Api.Mcp;

/// <summary>
/// The whole app as MCP tools, for an assistant acting as the user (Claude, an IDE): the tools
/// call the same services as the HTTP API, so the rules, the books (personal or a wallet's) and
/// the checks are the same. Amounts going in are ordinary numbers (1500.5 = 1 500,50); amounts
/// coming out are in minor units (fields ending in "Minor": 150050 = 1 500,50).
/// </summary>
[McpServerToolType]
public static class FinanceTools
{
    private const string BookHint = "A shared wallet's id (see get_profile) for the family's book; omit for the user's own.";

    // Overview

    [McpServerTool(Name = "get_profile", ReadOnly = true, Title = "Profile and wallets")]
    [Description("The user's currencies, language, default wallet and account, and the shared wallets they are in. Start here.")]
    public static async Task<object> GetProfile(IHttpContextAccessor http, ProfileService profiles, WalletService wallets, CancellationToken ct)
    {
        var userId = UserId(http);
        var profile = Unwrap(http, await profiles.GetAsync(userId, ct));
        return new { profile, wallets = await wallets.GetAllAsync(userId, ct) };
    }

    [McpServerTool(Name = "get_wallet_split", ReadOnly = true, Title = "Who owes whom in a shared wallet")]
    [Description("For a wallet whose spending is split: what each member paid, their share, their balance (positive: the others owe them) and the payments that even everybody out.")]
    public static async Task<WalletSplitResponse> GetWalletSplit(
        IHttpContextAccessor http, WalletService wallets, long walletId, string? currency = null, CancellationToken ct = default) =>
        Unwrap(http, await wallets.GetSplitAsync(UserId(http), walletId, currency, ct));

    [McpServerTool(Name = "record_settlement", Title = "Record that one member paid another back")]
    [Description("In a split wallet: fromUserId (the user when omitted) paid toUserId this amount. One side must be the user. Not spending: it evens out the count.")]
    public static async Task<WalletSplitResponse> RecordSettlement(
        IHttpContextAccessor http, WalletService wallets, long walletId, long toUserId, decimal amount, string currency,
        long? fromUserId = null, CancellationToken ct = default) =>
        Unwrap(http, await wallets.SettleAsync(UserId(http), walletId,
            new WalletSettlementRequest(toUserId, Minor(amount), currency, fromUserId), ct));

    [McpServerTool(Name = "get_summary", ReadOnly = true, Title = "Spending summary")]
    [Description("Income, expenses and balance with totals by category and by period. mode: 'month' (this month, default), '30days' or 'all'.")]
    public static async Task<object?> GetSummary(
        IHttpContextAccessor http, SummaryService summaries,
        [Description("'month', '30days' or 'all'.")] string? mode = "month",
        [Description("Currency to convert totals into: AMD, USD or RUB; the display currency when omitted.")] string? currency = null,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default) =>
        await summaries.GetAsync(UserId(http), mode, currency, null, null, ct, walletId)
        ?? throw new McpException(Text(http).NotWalletMember);

    // Transactions

    [McpServerTool(Name = "list_transactions", ReadOnly = true, Title = "Transactions")]
    [Description("The history, newest first, with optional text search and category filter.")]
    public static async Task<object> ListTransactions(
        IHttpContextAccessor http, TransactionService transactions,
        [Description("Text in the note or the category name.")] string? search = null,
        long? categoryId = null,
        [Description("How many, 1-100 (default 30).")] int limit = 30,
        int offset = 0,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default) =>
        await transactions.GetPageAsync(UserId(http), new TransactionQuery(search, categoryId), Math.Clamp(limit, 1, 100),
            Math.Max(0, offset), ct, walletId: walletId)
        ?? throw new McpException(Text(http).NotWalletMember);

    [McpServerTool(Name = "add_transaction", Title = "Record an expense or income")]
    [Description("Records an expense (default) or income. Without a currency the user's entry currency is used.")]
    public static async Task<TransactionResponse> AddTransaction(
        IHttpContextAccessor http, TransactionService transactions, ProfileService profiles,
        [Description("The amount, e.g. 1500 or 12.5.")] decimal amount,
        [Description("'expense' or 'income'.")] string type = "expense",
        [Description("AMD, USD or RUB.")] string? currency = null,
        [Description("From list_categories; must be in the same book.")] long? categoryId = null,
        string? note = null,
        [Description("The day it happened, yyyy-MM-dd; today when omitted.")] DateOnly? date = null,
        [Description(BookHint)] long? walletId = null,
        [Description("The account it was paid from or into (list_accounts).")] long? accountId = null,
        CancellationToken ct = default)
    {
        var userId = UserId(http);
        currency ??= Unwrap(http, await profiles.GetAsync(userId, ct)).EntryCurrency;
        return Unwrap(http, await transactions.CreateAsync(userId, new CreateTransactionRequest(
            Minor(amount), currency, categoryId, date?.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc), note, ParseType(type),
            WalletId: walletId, AccountId: accountId), ct));
    }

    [McpServerTool(Name = "record_bank_message", Title = "Record a bank's SMS or push")]
    [Description("Reads a bank's notification (Sber, T-Bank, Ameriabank, ACBA, …) and records it: the account from the card's digits, the category this merchant had before. A likely duplicate is not recorded unless recordDuplicate is true.")]
    public static async Task<CaptureResponse> RecordBankMessage(
        IHttpContextAccessor http, CaptureService capture, string text,
        bool recordDuplicate = false,
        [Description("Set the card's account to the balance the message reports.")] bool reconcileBalance = false,
        CancellationToken ct = default) =>
        Unwrap(http, await capture.CaptureAsync(UserId(http), new CaptureBankMessageRequest(text, recordDuplicate, reconcileBalance, Notify: false), ct));

    [McpServerTool(Name = "update_transaction", Title = "Change a transaction")]
    [Description("Changes the amount, currency, category, note, type or date of a transaction.")]
    public static async Task<TransactionResponse> UpdateTransaction(
        IHttpContextAccessor http, TransactionService transactions,
        long id,
        [Description("Unchanged when omitted.")] decimal? amount = null,
        [Description("Unchanged when omitted.")] string? currency = null,
        [Description("Unchanged when omitted; 0 takes the category away.")] long? categoryId = null,
        [Description("Unchanged when omitted; empty clears it.")] string? note = null,
        [Description("'expense' or 'income'; unchanged when omitted.")] string? type = null,
        [Description("yyyy-MM-dd; unchanged when omitted.")] DateOnly? date = null,
        CancellationToken ct = default)
    {
        // The service replaces the whole entry: what the assistant didn't mention keeps its value.
        var userId = UserId(http);
        var current = Unwrap(http, await transactions.GetAsync(userId, id, ct));
        return Unwrap(http, await transactions.UpdateAsync(userId, id, new UpdateTransactionRequest(
            amount is { } a ? Minor(a) : current.AmountMinor,
            currency ?? current.Currency,
            categoryId is 0 ? null : categoryId ?? current.CategoryId,
            note ?? current.Note ?? "",
            type is null ? null : ParseType(type),
            date?.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            current.TransactionTags.Select(t => t.TagId).ToList()), ct));
    }

    [McpServerTool(Name = "delete_transaction", Destructive = true, Title = "Delete a transaction")]
    public static async Task<string> DeleteTransaction(IHttpContextAccessor http, TransactionService transactions, long id, CancellationToken ct)
    {
        Unwrap(http, await transactions.DeleteAsync(UserId(http), id, ct));
        return "Deleted.";
    }

    [McpServerTool(Name = "list_categories", ReadOnly = true, Title = "Categories")]
    [Description("Categories of the user's own book and of their wallets (walletId tells which).")]
    public static Task<List<CategoryResponse>> ListCategories(IHttpContextAccessor http, CategoryService categories, CancellationToken ct) =>
        categories.GetAllAsync(UserId(http), ct);

    [McpServerTool(Name = "add_category", Title = "Add a category")]
    public static async Task<CategoryResponse> AddCategory(
        IHttpContextAccessor http, CategoryService categories, string name,
        [Description("An emoji.")] string? icon = null,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default) =>
        Unwrap(http, await categories.CreateAsync(UserId(http), new CreateCategoryRequest(name, icon, walletId), ct));

    // Accounts

    [McpServerTool(Name = "list_accounts", ReadOnly = true, Title = "Accounts and balances")]
    [Description("Cash, cards and deposits with balances (personal and the wallets'), and the total in the display currency.")]
    public static Task<AccountsResponse> ListAccounts(IHttpContextAccessor http, AccountService accounts, string? currency = null, CancellationToken ct = default) =>
        accounts.GetAllAsync(UserId(http), currency, ct);

    [McpServerTool(Name = "add_account", Title = "Add an account")]
    public static async Task<AccountResponse> AddAccount(
        IHttpContextAccessor http, AccountService accounts, string name,
        [Description("'cash', 'card', 'deposit' or 'other'.")] string kind,
        string currency,
        [Description("What is on it now.")] decimal balance = 0,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default) =>
        Unwrap(http, await accounts.CreateAsync(UserId(http), new CreateAccountRequest(name, kind, currency, Minor(balance), walletId), ct));

    [McpServerTool(Name = "set_account_balance", Title = "Set an account's balance")]
    [Description("The balance the bank (or the wallet) actually shows; the difference is recorded as a correction.")]
    public static async Task<AccountResponse> SetAccountBalance(IHttpContextAccessor http, AccountService accounts, long accountId, decimal balance, CancellationToken ct) =>
        Unwrap(http, await accounts.ReconcileAsync(UserId(http), accountId, new ReconcileAccountRequest(Minor(balance)), ct));

    [McpServerTool(Name = "get_account_history", ReadOnly = true, Title = "Account balance by day")]
    [Description("An account's balance at the end of each day (the last 90 by default, up to a year); from = to gives one day's balance.")]
    public static async Task<AccountHistoryResponse> GetAccountHistory(
        IHttpContextAccessor http, AccountService accounts, long accountId,
        [Description("yyyy-MM-dd")] DateOnly? from = null, [Description("yyyy-MM-dd")] DateOnly? to = null, CancellationToken ct = default) =>
        Unwrap(http, await accounts.GetHistoryAsync(UserId(http), accountId, from, to, ct));

    [McpServerTool(Name = "transfer", Title = "Move money between accounts")]
    [Description("Moves money between two accounts (not an expense). Between currencies, 'received' is what arrived; the day's rate when omitted.")]
    public static async Task<TransferResponse> Transfer(
        IHttpContextAccessor http, AccountService accounts, long fromAccountId, long toAccountId, decimal amount,
        decimal? received = null, string? note = null, CancellationToken ct = default) =>
        Unwrap(http, await accounts.CreateTransferAsync(UserId(http), new CreateTransferRequest(
            fromAccountId, toAccountId, Minor(amount), received is { } r ? Minor(r) : null, Note: note), ct));

    // Capital

    [McpServerTool(Name = "get_capital", ReadOnly = true, Title = "Net worth")]
    [Description("Net worth: money in accounts plus assets minus debts, each asset and debt, and the history by month.")]
    public static async Task<CapitalResponse> GetCapital(
        IHttpContextAccessor http, CapitalService capital, [Description(BookHint)] long? walletId = null, string? currency = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.GetAsync(UserId(http), walletId, currency, ct));

    [McpServerTool(Name = "add_asset", Title = "Add an asset")]
    public static async Task<AssetResponse> AddAsset(
        IHttpContextAccessor http, CapitalService capital, string name,
        [Description("'realestate', 'vehicle', 'investment', 'valuables' or 'other'.")] string kind,
        string currency, [Description("What it is worth now.")] decimal value,
        [Description(BookHint)] long? walletId = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.CreateAssetAsync(UserId(http), new CreateAssetRequest(name, kind, currency, Minor(value), walletId), ct));

    [McpServerTool(Name = "find_security", ReadOnly = true, Title = "Look up a Moscow Exchange ticker")]
    [Description("The exchange's name, current price and next dividend or coupon of a ticker (SBER, SU26238RMFS4, TMOS).")]
    public static async Task<SecurityResponse> FindSecurity(IHttpContextAccessor http, CapitalService capital, string ticker, CancellationToken ct = default) =>
        Unwrap(http, await capital.FindSecurityAsync(ticker, ct));

    [McpServerTool(Name = "add_holding", Title = "Add shares, bonds or fund units by ticker")]
    [Description("An investment valued at the Moscow Exchange's price from now on. The currency and name come from the exchange.")]
    public static async Task<AssetResponse> AddHolding(
        IHttpContextAccessor http, CapitalService capital, string ticker,
        [Description("Units held.")] decimal quantity,
        [Description("What they cost in all; today's value when omitted.")] decimal? cost = null,
        [Description("A name of your own; the exchange's when omitted.")] string? name = null,
        [Description(BookHint)] long? walletId = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.CreateAssetAsync(UserId(http), new CreateAssetRequest(
            name, "investment", "RUB", 0, walletId, Ticker: ticker, Quantity: quantity, CostMinor: cost is { } c ? Minor(c) : null), ct));

    [McpServerTool(Name = "trade_holding", Title = "Buy or sell units of a holding")]
    [Description("Positive quantity buys, negative sells. With accountId the money leaves or reaches that account. Returns the realized gain of a sale.")]
    public static async Task<TradeResponse> TradeHolding(
        IHttpContextAccessor http, CapitalService capital, long assetId, decimal quantity,
        [Description("Paid or received in all, fees included.")] decimal amount,
        long? accountId = null, [Description("yyyy-MM-dd; today when omitted.")] DateOnly? date = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.TradeAsync(UserId(http), assetId, new TradeRequest(quantity, Minor(amount), accountId, date), ct));

    [McpServerTool(Name = "record_asset_income", Title = "Record a dividend, coupon or rent")]
    [Description("Income an asset brought, after tax: recorded as income in the asset's book.")]
    public static async Task<PayoutResponse> RecordAssetIncome(
        IHttpContextAccessor http, CapitalService capital, long assetId, decimal amount,
        long? accountId = null, [Description("yyyy-MM-dd; today when omitted.")] DateOnly? date = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.RecordPayoutAsync(UserId(http), assetId, new PayoutRequest(Minor(amount), accountId, date), ct));

    [McpServerTool(Name = "value_asset", Title = "Update what an asset is worth")]
    public static async Task<AssetResponse> ValueAsset(IHttpContextAccessor http, CapitalService capital, long assetId, decimal value, string? note = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.ValueAssetAsync(UserId(http), assetId, new ValueAssetRequest(Minor(value), Note: note), ct));

    [McpServerTool(Name = "add_debt", Title = "Add a mortgage or loan")]
    [Description("Adds a debt. Its monthly payment (annuity for the term when not given) becomes a regular payment that lowers the balance; for a loan taken earlier the balance is counted from the payments already made unless given.")]
    public static async Task<LiabilityResponse> AddDebt(
        IHttpContextAccessor http, CapitalService capital, string name,
        [Description("'mortgage', 'loan', 'creditcard' or 'other'.")] string kind,
        string currency,
        [Description("The amount borrowed.")] decimal principal,
        [Description("Yearly interest in percent, e.g. 12.5.")] decimal annualRate,
        [Description("The term in months.")] int termMonths,
        [Description("The first payment, yyyy-MM-dd; its day is the day of every payment.")] DateOnly firstPaymentDate,
        decimal? monthlyPayment = null,
        [Description("Still owed today, from the bank.")] decimal? balance = null,
        [Description("The account the payment comes from.")] long? accountId = null,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default) =>
        Unwrap(http, await capital.CreateLiabilityAsync(UserId(http), new CreateLiabilityRequest(
            name, kind, currency, Minor(principal), annualRate, termMonths, firstPaymentDate,
            monthlyPayment is { } p ? Minor(p) : null, balance is { } b ? Minor(b) : null,
            AccountId: accountId, WalletId: walletId), ct));

    [McpServerTool(Name = "repay_debt", Title = "Repay a debt early")]
    [Description("Pays part of a debt ahead of time: mode 'term' keeps the payment and ends sooner, 'payment' keeps the end and lowers the payment.")]
    public static async Task<LiabilityResponse> RepayDebt(
        IHttpContextAccessor http, CapitalService capital, long debtId, decimal amount,
        string mode = "term", [Description("The account the money left.")] long? fromAccountId = null, CancellationToken ct = default) =>
        Unwrap(http, await capital.RepayAsync(UserId(http), debtId, new RepayLiabilityRequest(Minor(amount), mode, fromAccountId), ct));

    [McpServerTool(Name = "get_debt_schedule", ReadOnly = true, Title = "Repayment schedule")]
    public static async Task<LiabilityScheduleResponse> GetDebtSchedule(IHttpContextAccessor http, CapitalService capital, long debtId, CancellationToken ct) =>
        Unwrap(http, await capital.GetScheduleAsync(UserId(http), debtId, ct));

    // Plans

    [McpServerTool(Name = "list_recurring", ReadOnly = true, Title = "Regular payments")]
    [Description("Regular payments and income: amount, schedule, next date, payments left, last date.")]
    public static Task<List<RecurringTransactionResponse>> ListRecurring(IHttpContextAccessor http, RecurringTransactionService rules, CancellationToken ct) =>
        rules.GetAllAsync(UserId(http), ct);

    [McpServerTool(Name = "add_recurring", Title = "Add a regular payment")]
    [Description("A payment or income recorded by itself: the first date fixes the day (15th of every month, the same day every year).")]
    public static async Task<RecurringTransactionResponse> AddRecurring(
        IHttpContextAccessor http, RecurringTransactionService rules,
        decimal amount, string currency,
        [Description("'Monthly', 'Yearly', 'Weekly' or 'Daily'.")] string pattern,
        [Description("The first payment, yyyy-MM-dd.")] DateOnly firstDate,
        string? note = null,
        [Description("'expense' or 'income'.")] string type = "expense",
        long? categoryId = null,
        [Description("Stop after this many payments in all.")] int? count = null,
        [Description("No payments after this day, yyyy-MM-dd.")] DateOnly? endDate = null,
        long? accountId = null,
        [Description(BookHint)] long? walletId = null,
        [Description("Every this many periods: 3 with Monthly is quarterly.")] int every = 1,
        CancellationToken ct = default) =>
        Unwrap(http, await rules.CreateAsync(UserId(http), new CreateRecurringTransactionRequest(
            Minor(amount), currency, categoryId, note, pattern, firstDate, ParseType(type), walletId, count, endDate, accountId, every), ct));

    [McpServerTool(Name = "update_recurring", Title = "Change a regular payment")]
    [Description("Changes the amount, the day (firstDate), how it ends or pauses it. end: 'never', 'count' (with count) or 'date' (with endDate); omit to keep.")]
    public static async Task<RecurringTransactionResponse> UpdateRecurring(
        IHttpContextAccessor http, RecurringTransactionService rules,
        long id, decimal amount, string currency,
        bool active = true,
        string? note = null,
        string? pattern = null,
        DateOnly? firstDate = null,
        string? end = null,
        int? count = null,
        DateOnly? endDate = null,
        [Description("Every this many periods; unchanged when omitted.")] int? every = null,
        CancellationToken ct = default) =>
        Unwrap(http, await rules.UpdateAsync(UserId(http), id, new UpdateRecurringTransactionRequest(
            Minor(amount), currency, null, note, active, pattern, null, firstDate, end, count, endDate, Interval: every), ct));

    [McpServerTool(Name = "delete_recurring", Destructive = true, Title = "Delete a regular payment")]
    public static async Task<string> DeleteRecurring(IHttpContextAccessor http, RecurringTransactionService rules, long id, CancellationToken ct)
    {
        Unwrap(http, await rules.DeleteAsync(UserId(http), id, ct));
        return "Deleted.";
    }

    [McpServerTool(Name = "list_budgets", ReadOnly = true, Title = "Budgets")]
    [Description("Active budgets with the limit and what is spent in the current window (this month for a monthly one).")]
    public static Task<List<BudgetResponse>> ListBudgets(IHttpContextAccessor http, BudgetService budgets, CancellationToken ct) =>
        budgets.GetActiveAsync(UserId(http), ct);

    [McpServerTool(Name = "add_budget", Title = "Add a budget")]
    [Description("A spending limit for a category (or all spending), every month by default.")]
    public static async Task<BudgetResponse> AddBudget(
        IHttpContextAccessor http, BudgetService budgets, decimal limit, string currency,
        [Description("Omit for all spending.")] long? categoryId = null,
        [Description("'monthly' (default) or 'custom' (with from and to).")] string period = "monthly",
        DateOnly? from = null, DateOnly? to = null,
        [Description(BookHint)] long? walletId = null,
        CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = (from ?? new DateOnly(today.Year, today.Month, 1)).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime? endUtc = to?.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        return Unwrap(http, await budgets.CreateAsync(UserId(http), new CreateBudgetRequest(Minor(limit), currency, categoryId, start, endUtc, walletId, period), ct));
    }

    [McpServerTool(Name = "delete_budget", Destructive = true, Title = "Delete a budget")]
    public static async Task<string> DeleteBudget(IHttpContextAccessor http, BudgetService budgets, long id, CancellationToken ct)
    {
        Unwrap(http, await budgets.DeleteAsync(UserId(http), id, ct));
        return "Deleted.";
    }

    [McpServerTool(Name = "list_reserves", ReadOnly = true, Title = "Reserves for rare payments")]
    [Description("Money set aside for payments that come once in a while (insurance, a new laptop): what to set aside this month and the status.")]
    public static Task<ReservesResponse> ListReserves(IHttpContextAccessor http, ReserveService reserves, CancellationToken ct) =>
        reserves.GetAllAsync(UserId(http), ct);

    [McpServerTool(Name = "set_aside", Title = "Set money aside for a reserve")]
    [Description("Adds to a reserve (negative takes back). With fromAccountId the money also moves to the reserve's savings account.")]
    public static async Task<ReserveResponse> SetAside(
        IHttpContextAccessor http, ReserveService reserves, long reserveId, decimal amount, long? fromAccountId = null, CancellationToken ct = default) =>
        Unwrap(http, await reserves.SetAsideAsync(UserId(http), reserveId, new SetAsideRequest(Minor(amount), fromAccountId), ct));

    // Reports and reconciliation

    [McpServerTool(Name = "get_reports", ReadOnly = true, Title = "Reports and forecast")]
    [Description("Income, spending and savings rate by month, top categories, budgets against spending, net worth history and structure, a 12-month balance forecast and how long the money would last.")]
    public static async Task<object> GetReports(
        IHttpContextAccessor http, ReportService reports, [Description(BookHint)] long? walletId = null, string? currency = null,
        [Description("How many months back, 2-36.")] int months = 12, CancellationToken ct = default) =>
        Unwrap(http, await reports.GetAsync(UserId(http), walletId, currency, months, ct));

    [McpServerTool(Name = "get_reconciliation", ReadOnly = true, Title = "Numbers to check")]
    [Description("Every number of a book that drifts from reality: account balances, asset values, debts, reserves, regular payment and budget amounts. Use with reconcile.")]
    public static async Task<ReconciliationResponse> GetReconciliation(
        IHttpContextAccessor http, ReconciliationService reconciliation, [Description(BookHint)] long? walletId = null, CancellationToken ct = default) =>
        Unwrap(http, await reconciliation.GetAsync(UserId(http), walletId, ct));

    [McpServerTool(Name = "reconcile", Title = "Bring the numbers in line with reality")]
    [Description("Saves new numbers in one go (all or nothing); pass only what changed. Amounts here are in minor units (×100), as get_reconciliation returns them.")]
    public static async Task<ReconcileResult> Reconcile(
        IHttpContextAccessor http, ReconciliationService reconciliation, ReconcileRequest changes, CancellationToken ct) =>
        Unwrap(http, await reconciliation.ApplyAsync(UserId(http), changes, ct));

    // Helpers

    private static long UserId(IHttpContextAccessor http) =>
        http.HttpContext?.User.GetUserId() ?? throw new McpException("Not signed in.");

    private static ErrorText Text(IHttpContextAccessor http) =>
        http.HttpContext?.GetErrorText() ?? ErrorText.En;

    private static T Unwrap<T>(IHttpContextAccessor http, Result<T> result) =>
        result.IsSuccess ? result.Value! : throw new McpException(result.Error!.Describe(Text(http)));

    private static void Unwrap(IHttpContextAccessor http, Result result)
    {
        if (!result.IsSuccess)
            throw new McpException(result.Error!.Describe(Text(http)));
    }

    private static long Minor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    private static TransactionType ParseType(string type) =>
        string.Equals(type, "income", StringComparison.OrdinalIgnoreCase) ? TransactionType.Income : TransactionType.Expense;
}
