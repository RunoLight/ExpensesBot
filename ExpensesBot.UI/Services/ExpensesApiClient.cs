using System.Globalization;
using System.Net.Http.Json;
using ExpensesBot.UI.Models;

namespace ExpensesBot.UI.Services;

/// <summary>
/// Typed client for ExpensesBot.Api. Authentication headers are added by
/// <see cref="TelegramAuthHandler"/>, so every method is safe to call concurrently.
/// </summary>
public sealed class ExpensesApiClient(HttpClient http)
{
    // Categories

    public async Task<List<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) =>
        await GetAsync<List<CategoryDto>>("api/v1/categories", ct) ?? [];

    /// <param name="walletId">A shared wallet to create it in; null for a personal category.</param>
    public Task<CategoryDto> CreateCategoryAsync(string name, string? icon = null, long? walletId = null, CancellationToken ct = default) =>
        SendAsync<CategoryDto>(HttpMethod.Post, "api/v1/categories", new { Name = name, Icon = icon, WalletId = walletId }, ct);

    public Task<CategoryDto> UpdateCategoryAsync(long id, string name, string? icon, CancellationToken ct = default) =>
        SendAsync<CategoryDto>(HttpMethod.Put, $"api/v1/categories/{id}", new { Name = name, Icon = icon }, ct);

    public Task DeleteCategoryAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/categories/{id}", null, ct);

    public Task<CategoryDto> ArchiveCategoryAsync(long id, CancellationToken ct = default) =>
        SendAsync<CategoryDto>(HttpMethod.Post, $"api/v1/categories/{id}/archive", null, ct);

    // Transactions

    /// <summary>
    /// A page of the history; the API filters and sorts, and converts foreign
    /// amounts into <paramref name="currency"/> at the rate of each transaction's day.
    /// </summary>
    public async Task<List<TransactionDto>> GetTransactionsAsync(HistoryFilter filter, int offset = 0,
        int limit = HistoryFilter.PageSize, string? currency = null, long? walletId = null, CancellationToken ct = default) =>
        await GetAsync<List<TransactionDto>>(
            $"api/v1/transactions?{filter.ToQueryString()}&limit={limit}&offset={offset}" +
            (currency is null ? "" : $"&currency={Uri.EscapeDataString(currency)}") +
            (walletId is { } id ? $"&walletId={id}" : ""), ct) ?? [];

    public Task<TransactionDto> CreateTransactionAsync(
        long amountMinor,
        string currency,
        long? categoryId,
        string? note,
        TransactionType type = TransactionType.Expense,
        IEnumerable<long>? tagIds = null,
        long? walletId = null,
        string? idempotencyKey = null,
        DateTime? occurredAtUtc = null,
        long? accountId = null,
        CancellationToken ct = default) =>
        SendAsync<TransactionDto>(HttpMethod.Post, "api/v1/transactions", new
        {
            AmountMinor = amountMinor,
            Currency = currency,
            CategoryId = categoryId,
            OccurredAtUtc = occurredAtUtc,
            Note = note,
            Type = type,
            TagIds = tagIds?.ToList(),
            WalletId = walletId,
            AccountId = accountId
        }, ct, idempotencyKey);

    public Task<TransactionDto> UpdateTransactionAsync(
        long id,
        long amountMinor,
        string currency,
        long? categoryId,
        string? note,
        TransactionType? type = null,
        DateTime? occurredAtUtc = null,
        IEnumerable<long>? tagIds = null,
        long? walletId = null,
        long? accountId = null,
        CancellationToken ct = default) =>
        SendAsync<TransactionDto>(HttpMethod.Put, $"api/v1/transactions/{id}", new
        {
            AmountMinor = amountMinor,
            Currency = currency,
            CategoryId = categoryId,
            Note = note,
            Type = type,
            OccurredAtUtc = occurredAtUtc,
            TagIds = tagIds?.ToList(),
            // The API reads 0 as "personal" / "no account" and a missing value as "leave it".
            WalletId = walletId ?? 0,
            AccountId = accountId ?? 0
        }, ct);

    // Accounts and transfers

    /// <summary>Every account the user can use, with balances; the total is in <paramref name="currency"/>.</summary>
    public async Task<AccountsDto> GetAccountsAsync(string currency, CancellationToken ct = default) =>
        await GetAsync<AccountsDto>($"api/v1/accounts?currency={Uri.EscapeDataString(currency)}", ct) ?? AccountsDto.Empty(currency);

    public Task<AccountDto> CreateAccountAsync(string name, string kind, string currency, long openingBalanceMinor, long? walletId,
        string? cardSuffix = null, CancellationToken ct = default) =>
        SendAsync<AccountDto>(HttpMethod.Post, "api/v1/accounts", new
        {
            Name = name,
            Kind = kind,
            Currency = currency,
            OpeningBalanceMinor = openingBalanceMinor,
            WalletId = walletId,
            CardSuffix = cardSuffix
        }, ct);

    public Task<AccountDto> UpdateAccountAsync(long id, string name, string kind, long openingBalanceMinor, bool isArchived,
        string? cardSuffix = null, CancellationToken ct = default) =>
        SendAsync<AccountDto>(HttpMethod.Put, $"api/v1/accounts/{id}", new
        {
            Name = name,
            Kind = kind,
            OpeningBalanceMinor = openingBalanceMinor,
            IsArchived = isArchived,
            CardSuffix = cardSuffix ?? ""
        }, ct);

    public Task DeleteMoneyAccountAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/accounts/{id}", null, ct);

    /// <summary>The balance the bank actually shows; the server records the difference as a correction.</summary>
    public Task<AccountDto> ReconcileAccountAsync(long id, long balanceMinor, CancellationToken ct = default) =>
        SendAsync<AccountDto>(HttpMethod.Post, $"api/v1/accounts/{id}/reconcile", new { BalanceMinor = balanceMinor }, ct);

    public async Task<List<TransferDto>> GetTransfersAsync(int limit = 20, CancellationToken ct = default) =>
        await GetAsync<List<TransferDto>>($"api/v1/transfers?limit={limit}", ct) ?? [];

    /// <param name="toAmountMinor">What arrived, for an exchange; null uses the day's central bank rate.</param>
    public Task<TransferDto> CreateTransferAsync(long fromAccountId, long toAccountId, long fromAmountMinor, long? toAmountMinor,
        string? note, CancellationToken ct = default) =>
        SendAsync<TransferDto>(HttpMethod.Post, "api/v1/transfers", new
        {
            FromAccountId = fromAccountId,
            ToAccountId = toAccountId,
            FromAmountMinor = fromAmountMinor,
            ToAmountMinor = toAmountMinor,
            Note = note
        }, ct);

    public Task DeleteTransferAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/transfers/{id}", null, ct);

    public Task DeleteTransactionAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/transactions/{id}", null, ct);

    public Task<BulkCreateResponse> BulkCreateTransactionsAsync(
        IReadOnlyList<BulkTransactionRequest> requests,
        CancellationToken ct = default) =>
        SendAsync<BulkCreateResponse>(HttpMethod.Post, "api/v1/transactions/bulk", requests, ct);

    /// <param name="mode">"all", "30days" or "month".</param>
    /// <param name="currency">Currency all totals are converted into.</param>
    /// <param name="month">
    /// In month mode, the first day of the month to show. Its bounds are sent in the device's
    /// time zone, so a late-evening entry on the 31st doesn't land in the next month.
    /// </param>
    public async Task<UserSummaryDto> GetSummaryAsync(
        string mode,
        string currency,
        DateTime? month = null,
        long? walletId = null,
        CancellationToken ct = default)
    {
        var url = $"api/v1/transactions/summary?mode={Uri.EscapeDataString(mode)}&currency={Uri.EscapeDataString(currency)}";

        if (walletId is { } id)
            url += $"&walletId={id}";

        if (mode == "month" && month is { } first)
        {
            var start = DateTime.SpecifyKind(new DateTime(first.Year, first.Month, 1), DateTimeKind.Local);
            var from = start.ToUniversalTime();
            var to = start.AddMonths(1).ToUniversalTime().AddTicks(-1);
            url += $"&from={Uri.EscapeDataString(from.ToString("o"))}&to={Uri.EscapeDataString(to.ToString("o"))}";
        }

        return await GetAsync<UserSummaryDto>(url, ct) ?? UserSummaryDto.Empty(currency);
    }

    public Task<byte[]> ExportCsvAsync(CancellationToken ct = default) =>
        http.GetByteArrayAsync("api/v1/transactions/export", ct);

    /// <summary>End-of-day balances of an account; the last 90 days without dates, one day with from = to.</summary>
    public async Task<AccountHistoryDto?> GetAccountHistoryAsync(long id, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default) =>
        await GetAsync<AccountHistoryDto>($"api/v1/accounts/{id}/history" +
            (from is { } f ? $"?from={f:yyyy-MM-dd}&to={(to ?? f):yyyy-MM-dd}" : ""), ct);

    // Capital: assets, debts, net worth

    public async Task<CapitalDto> GetCapitalAsync(string currency, long? walletId, CancellationToken ct = default) =>
        await GetAsync<CapitalDto>($"api/v1/capital?currency={Uri.EscapeDataString(currency)}" +
                                   (walletId is { } id ? $"&walletId={id}" : ""), ct) ?? CapitalDto.Empty(currency);

    public Task<AssetDto> CreateAssetAsync(AssetForm form, long? walletId, CancellationToken ct = default) =>
        SendAsync<AssetDto>(HttpMethod.Post, "api/v1/assets", form.ByTicker
            ? new
            {
                form.Name,
                form.Kind,
                form.Currency,
                ValueMinor = 0L,
                WalletId = walletId,
                Ticker = (string?)form.Ticker.Trim().ToUpperInvariant(),
                Quantity = (decimal?)form.Quantity,
                CostMinor = form.Cost > 0 ? Money.ToMinor(form.Cost) : (long?)null
            }
            : new
            {
                form.Name,
                form.Kind,
                form.Currency,
                ValueMinor = Money.ToMinor(form.Value),
                WalletId = walletId,
                Ticker = (string?)null,
                Quantity = (decimal?)null,
                CostMinor = (long?)null
            }, ct);

    /// <summary>The exchange's name, price and next payout of a ticker; null when it doesn't know it.</summary>
    public Task<SecurityDto?> FindSecurityAsync(string ticker, CancellationToken ct = default) =>
        GetAsync<SecurityDto>($"api/v1/securities/{Uri.EscapeDataString(ticker.Trim().ToUpperInvariant())}", ct);

    public Task<TradeResultDto> TradeAsync(HoldingTrade trade, CancellationToken ct = default) =>
        SendAsync<TradeResultDto>(HttpMethod.Post, $"api/v1/assets/{trade.AssetId}/trades",
            new { trade.Quantity, trade.AmountMinor, trade.AccountId }, ct);

    public Task RecordPayoutAsync(AssetPayout payout, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/v1/assets/{payout.AssetId}/payouts", new { payout.AmountMinor, payout.AccountId }, ct);

    public Task<AssetDto> UpdateAssetAsync(long id, AssetForm form, CancellationToken ct = default) =>
        SendAsync<AssetDto>(HttpMethod.Put, $"api/v1/assets/{id}", new { form.Name, form.Kind, IsArchived = form.Archived }, ct);

    public Task<AssetDto> ValueAssetAsync(long id, long valueMinor, CancellationToken ct = default) =>
        SendAsync<AssetDto>(HttpMethod.Post, $"api/v1/assets/{id}/valuations", new { ValueMinor = valueMinor }, ct);

    public Task DeleteAssetAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/assets/{id}", null, ct);

    public Task<LiabilityDto> CreateLiabilityAsync(LiabilityForm form, long? walletId, CancellationToken ct = default) =>
        SendAsync<LiabilityDto>(HttpMethod.Post, "api/v1/liabilities", new
        {
            form.Name,
            form.Kind,
            form.Currency,
            PrincipalMinor = Money.ToMinor(form.Principal),
            AnnualRate = (decimal)form.AnnualRate,
            form.TermMonths,
            FirstPaymentDate = DateOnly.FromDateTime(form.FirstPayment),
            MonthlyPaymentMinor = form.Payment > 0 ? Money.ToMinor(form.Payment) : (long?)null,
            BalanceMinor = form.Balance > 0 ? Money.ToMinor(form.Balance) : (long?)null,
            form.AddPayment,
            form.AccountId,
            WalletId = walletId
        }, ct);

    public Task<LiabilityDto> UpdateLiabilityAsync(long id, LiabilityForm form, CancellationToken ct = default) =>
        SendAsync<LiabilityDto>(HttpMethod.Put, $"api/v1/liabilities/{id}", new
        {
            form.Name,
            form.Kind,
            AnnualRate = (decimal)form.AnnualRate,
            BalanceMinor = Money.ToMinor(form.Balance),
            MonthlyPaymentMinor = Money.ToMinor(form.Payment),
            IsClosed = form.Closed
        }, ct);

    public Task<LiabilityDto> RepayLiabilityAsync(LiabilityRepayment repayment, CancellationToken ct = default) =>
        SendAsync<LiabilityDto>(HttpMethod.Post, $"api/v1/liabilities/{repayment.LiabilityId}/repay",
            new { repayment.AmountMinor, repayment.Mode, repayment.FromAccountId }, ct);

    public async Task<LiabilityScheduleDto?> GetLiabilityScheduleAsync(long id, CancellationToken ct = default) =>
        await GetAsync<LiabilityScheduleDto>($"api/v1/liabilities/{id}/schedule", ct);

    public Task DeleteLiabilityAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/liabilities/{id}", null, ct);

    // Access tokens (MCP)

    /// <summary>Where MCP clients connect: the API's /mcp.</summary>
    public string McpUrl => new Uri(http.BaseAddress!, "mcp").ToString();

    public async Task<List<ApiTokenDto>> GetApiTokensAsync(CancellationToken ct = default) =>
        await GetAsync<List<ApiTokenDto>>("api/v1/profile/tokens", ct) ?? [];

    public Task<CreatedApiTokenDto> CreateApiTokenAsync(string name, CancellationToken ct = default) =>
        SendAsync<CreatedApiTokenDto>(HttpMethod.Post, "api/v1/profile/tokens", new { Name = name }, ct);

    public Task DeleteApiTokenAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/profile/tokens/{id}", null, ct);

    // The Android app

    /// <summary>Starts signing in through the bot; no credentials needed.</summary>
    public Task<DeviceLoginStartedDto> StartDeviceLoginAsync(string deviceName, CancellationToken ct = default) =>
        SendAsync<DeviceLoginStartedDto>(HttpMethod.Post, "api/v1/device-login", new { DeviceName = deviceName }, ct);

    public Task<DeviceLoginPollDto> PollDeviceLoginAsync(string pollSecret, CancellationToken ct = default) =>
        SendAsync<DeviceLoginPollDto>(HttpMethod.Post, "api/v1/device-login/poll", new { PollSecret = pollSecret }, ct);

    /// <summary>A bank's notification as text; recorded without asking, like an SMS from an automation.</summary>
    public Task<CaptureDto> CaptureBankMessageAsync(string text, CancellationToken ct = default) =>
        SendAsync<CaptureDto>(HttpMethod.Post, "api/v1/capture/bank-message", new { Text = text }, ct);

    /// <summary>A photo of a receipt (JPEG/PNG/WebP).</summary>
    public Task<CaptureDto> CaptureReceiptAsync(byte[] image, CancellationToken ct = default) =>
        SendAsync<CaptureDto>(HttpMethod.Post, "api/v1/capture/receipt", new { Image = Convert.ToBase64String(image) }, ct);

    /// <summary>A bank statement: a preview of new rows and duplicates, or (commit) the import.</summary>
    public Task<StatementImportDto> ImportStatementAsync(StatementImportForm form, CancellationToken ct = default) =>
        SendAsync<StatementImportDto>(HttpMethod.Post, "api/v1/import/statement", form, ct);

    // Reports

    public async Task<ReportsDto?> GetReportsAsync(string currency, long? walletId, int months = 12, CancellationToken ct = default) =>
        await GetAsync<ReportsDto>($"api/v1/reports?currency={Uri.EscapeDataString(currency)}&months={months}" +
                                   (walletId is { } id ? $"&walletId={id}" : ""), ct);

    // Reconciliation

    public async Task<ReconciliationDto?> GetReconciliationAsync(long? walletId, CancellationToken ct = default) =>
        await GetAsync<ReconciliationDto>("api/v1/reconciliation" + (walletId is { } id ? $"?walletId={id}" : ""), ct);

    /// <summary>Sends only what changed; the server applies it all or nothing.</summary>
    public Task<ReconcileResultDto> ReconcileAsync(object request, CancellationToken ct = default) =>
        SendAsync<ReconcileResultDto>(HttpMethod.Post, "api/v1/reconciliation", request, ct);

    // Recurring transactions

    public async Task<List<RecurringTransactionDto>> GetRecurringTransactionsAsync(CancellationToken ct = default) =>
        await GetAsync<List<RecurringTransactionDto>>("api/v1/recurring", ct) ?? [];

    public Task<RecurringTransactionDto> CreateRecurringTransactionAsync(
        RecurringTransactionForm form,
        long amountMinor,
        long? walletId = null,
        CancellationToken ct = default) =>
        SendAsync<RecurringTransactionDto>(HttpMethod.Post, "api/v1/recurring", new
        {
            AmountMinor = amountMinor,
            form.Currency,
            form.CategoryId,
            form.Note,
            form.Pattern,
            form.Type,
            WalletId = walletId,
            StartDate = form.Start,
            form.MaxOccurrences,
            EndDate = form.EndDateOnly,
            form.AccountId,
            Interval = Math.Max(1, form.Interval)
        }, ct);

    public Task<RecurringTransactionDto> UpdateRecurringTransactionAsync(
        long id,
        RecurringTransactionForm form,
        long amountMinor,
        CancellationToken ct = default) =>
        SendAsync<RecurringTransactionDto>(HttpMethod.Put, $"api/v1/recurring/{id}", new
        {
            AmountMinor = amountMinor,
            form.Currency,
            form.CategoryId,
            // An empty note clears it; null would keep the old one.
            Note = form.Note ?? "",
            IsActive = !form.Paused,
            form.Pattern,
            form.Type,
            StartDate = form.Start,
            form.End,
            form.MaxOccurrences,
            EndDate = form.EndDateOnly,
            // 0 takes the account away; null would keep it.
            AccountId = form.AccountId ?? 0,
            Interval = Math.Max(1, form.Interval)
        }, ct);

    public Task ExecuteRecurringTransactionAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/v1/recurring/{id}/execute", null, ct);

    public Task DeleteRecurringTransactionAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/recurring/{id}", null, ct);

    // Budgets

    public async Task<List<BudgetDto>> GetBudgetsAsync(CancellationToken ct = default) =>
        await GetAsync<List<BudgetDto>>("api/v1/budgets", ct) ?? [];

    public Task<BudgetDto> CreateBudgetAsync(
        long amountMinor,
        string currency,
        long? categoryId,
        DateTime startDateUtc,
        DateTime? endDateUtc,
        long? walletId = null,
        string period = "custom",
        CancellationToken ct = default) =>
        SendAsync<BudgetDto>(HttpMethod.Post, "api/v1/budgets", new
        {
            AmountMinor = amountMinor,
            Currency = currency,
            CategoryId = categoryId,
            StartDateUtc = startDateUtc,
            EndDateUtc = endDateUtc,
            WalletId = walletId,
            Period = period
        }, ct);

    public Task<BudgetDto> UpdateBudgetAsync(
        long id,
        long amountMinor,
        string currency,
        long? categoryId,
        DateTime startDateUtc,
        DateTime? endDateUtc,
        string period = "custom",
        CancellationToken ct = default) =>
        SendAsync<BudgetDto>(HttpMethod.Put, $"api/v1/budgets/{id}", new
        {
            AmountMinor = amountMinor,
            Currency = currency,
            CategoryId = categoryId,
            StartDateUtc = startDateUtc,
            EndDateUtc = endDateUtc,
            Period = period
        }, ct);

    public Task DeleteBudgetAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/budgets/{id}", null, ct);

    // Exchange rates

    public async Task<List<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default) =>
        await GetAsync<List<ExchangeRateDto>>("api/v1/exchange/rates", ct) ?? [];

    // Profile

    public async Task<UserProfileDto> GetProfileAsync(CancellationToken ct = default) =>
        await GetAsync<UserProfileDto>("api/v1/profile", ct)
        ?? throw new InvalidOperationException("API returned an empty response.");

    /// <summary>Aggregate usage statistics; only the developer's account gets them.</summary>
    public async Task<UsageReportDto> GetUsageStatsAsync(CancellationToken ct = default) =>
        await GetAsync<UsageReportDto>("api/v1/admin/stats", ct)
        ?? throw new InvalidOperationException("API returned an empty response.");

    /// <summary>The currency totals, conversions and notifications are shown in.</summary>
    public Task SetDisplayCurrencyAsync(string currency, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/display-currency", new { Currency = currency }, ct);

    /// <summary>The currency new transactions get in the bot and the add form when none is picked.</summary>
    public Task SetEntryCurrencyAsync(string currency, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/entry-currency", new { Currency = currency }, ct);

    /// <summary>The shared wallet new entries go into in the bot and the add form; null for personal.</summary>
    public Task SetDefaultWalletAsync(long? walletId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/default-wallet", new { WalletId = walletId }, ct);

    /// <summary>The account new entries go to in the bot and the add form; null for none.</summary>
    /// <summary>Which summaries the bot sends: the week's on Sundays, the month's on the 1st.</summary>
    public async Task<OnboardingDto?> GetOnboardingAsync(CancellationToken ct = default) =>
        await GetAsync<OnboardingDto>("api/v1/profile/onboarding", ct);

    public Task<OnboardingDto> SetOnboardingHiddenAsync(bool hidden, CancellationToken ct = default) =>
        SendAsync<OnboardingDto>(HttpMethod.Put, "api/v1/profile/onboarding", new { Hidden = hidden }, ct);

    public Task SetReportsAsync(bool weekly, bool monthly, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/reports", new { Weekly = weekly, Monthly = monthly }, ct);

    public Task SetDefaultAccountAsync(long? accountId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/default-account", new { AccountId = accountId }, ct);

    /// <summary>How the user hears about other members' entries: "each", "digest" or "off".</summary>
    public Task SetWalletAlertsAsync(string mode, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/wallet-alerts", new { Mode = mode }, ct);

    /// <summary>An idea or problem report; the server forwards it to the developer.</summary>
    /// <param name="kind">"idea", "problem" or "other".</param>
    public Task SendFeedbackAsync(string kind, string text, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "api/v1/feedback", new { Kind = kind, Text = text, AppVersion = AppInfo.Client.ToString() }, ct);

    /// <param name="language">"en" or "ru".</param>
    public Task SetLanguageAsync(string language, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, "api/v1/profile/language", new { Language = language }, ct);

    public Task DeleteAccountAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, "api/v1/profile", null, ct);

    // Reserves

    public async Task<ReservesDto> GetReservesAsync(CancellationToken ct = default) =>
        await GetAsync<ReservesDto>("api/v1/reserves", ct) ?? ReservesDto.Empty("AMD");

    public Task<ReserveDto> CreateReserveAsync(ReserveForm form, long? walletId, CancellationToken ct = default) =>
        SendAsync<ReserveDto>(HttpMethod.Post, "api/v1/reserves", new
        {
            form.Name,
            form.Kind,
            AmountMinor = Money.ToMinor(form.Amount),
            form.Currency,
            form.IntervalMonths,
            NextDueDate = DateOnly.FromDateTime(form.NextDueDate!.Value),
            SavedMinor = Money.ToMinor(form.Saved),
            form.CategoryId,
            form.AccountId,
            WalletId = walletId
        }, ct);

    public Task<ReserveDto> UpdateReserveAsync(long id, ReserveForm form, CancellationToken ct = default) =>
        SendAsync<ReserveDto>(HttpMethod.Put, $"api/v1/reserves/{id}", new
        {
            form.Name,
            form.Kind,
            AmountMinor = Money.ToMinor(form.Amount),
            form.IntervalMonths,
            NextDueDate = DateOnly.FromDateTime(form.NextDueDate!.Value),
            SavedMinor = Money.ToMinor(form.Saved),
            form.CategoryId,
            form.AccountId
        }, ct);

    public Task DeleteReserveAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/reserves/{id}", null, ct);

    public Task<ReserveDto> SetAsideAsync(ReserveSetAside setAside, CancellationToken ct = default) =>
        SendAsync<ReserveDto>(HttpMethod.Post, $"api/v1/reserves/{setAside.ReserveId}/set-aside",
            new { setAside.AmountMinor, setAside.FromAccountId }, ct);

    public Task PayReserveAsync(ReservePayment payment, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/v1/reserves/{payment.ReserveId}/pay", new { payment.AmountMinor }, ct);

    // Goals

    public async Task<List<GoalDto>> GetGoalsAsync(CancellationToken ct = default) =>
        await GetAsync<List<GoalDto>>("api/v1/goals", ct) ?? [];

    public Task<GoalDto> CreateGoalAsync(
        string name,
        long targetAmountMinor,
        string currency,
        long? categoryId,
        DateTime? targetDateUtc,
        long? walletId = null,
        CancellationToken ct = default) =>
        SendAsync<GoalDto>(HttpMethod.Post, "api/v1/goals", new
        {
            Name = name,
            TargetAmountMinor = targetAmountMinor,
            Currency = currency,
            CategoryId = categoryId,
            TargetDateUtc = targetDateUtc,
            WalletId = walletId
        }, ct);

    public Task<GoalDto> UpdateGoalAsync(
        long id,
        string name,
        long targetAmountMinor,
        DateTime? targetDateUtc,
        CancellationToken ct = default) =>
        SendAsync<GoalDto>(HttpMethod.Put, $"api/v1/goals/{id}", new
        {
            Name = name,
            TargetAmountMinor = targetAmountMinor,
            TargetDateUtc = targetDateUtc,
            IsActive = true
        }, ct);

    public Task DeleteGoalAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/goals/{id}", null, ct);

    public Task ContributeToGoalAsync(long id, long amountMinor, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/v1/goals/{id}/contribute", new { AmountMinor = amountMinor }, ct);

    // Tags

    public async Task<List<TagDto>> GetTagsAsync(CancellationToken ct = default) =>
        await GetAsync<List<TagDto>>("api/v1/tags", ct) ?? [];

    public Task<TagDto> CreateTagAsync(string name, string color = "#36A2EB", CancellationToken ct = default) =>
        SendAsync<TagDto>(HttpMethod.Post, "api/v1/tags", new { Name = name, Color = color }, ct);

    public Task<TagDto> UpdateTagAsync(long id, string name, string color, CancellationToken ct = default) =>
        SendAsync<TagDto>(HttpMethod.Put, $"api/v1/tags/{id}", new { Name = name, Color = color }, ct);

    public Task DeleteTagAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/tags/{id}", null, ct);

    // Shared wallets

    public async Task<List<WalletDto>> GetWalletsAsync(CancellationToken ct = default) =>
        await GetAsync<List<WalletDto>>("api/v1/wallets", ct) ?? [];

    public Task<WalletDto> CreateWalletAsync(string name, CancellationToken ct = default) =>
        SendAsync<WalletDto>(HttpMethod.Post, "api/v1/wallets", new { Name = name }, ct);

    public Task<WalletDto> JoinWalletAsync(string code, CancellationToken ct = default) =>
        SendAsync<WalletDto>(HttpMethod.Post, "api/v1/wallets/join", new { Code = code }, ct);

    /// <summary>Whether members may edit and delete each other's entries (owner only).</summary>
    public async Task<WalletSplitDto?> GetWalletSplitAsync(long walletId, CancellationToken ct = default) =>
        await GetAsync<WalletSplitDto>($"api/v1/wallets/{walletId}/split", ct);

    public Task<WalletSplitDto> UpdateWalletSplitAsync(WalletSplitSettings settings, CancellationToken ct = default) =>
        SendAsync<WalletSplitDto>(HttpMethod.Put, $"api/v1/wallets/{settings.WalletId}/split",
            new { settings.Enabled, Weights = settings.Weights.ToDictionary(x => x.Key.ToString(CultureInfo.InvariantCulture), x => x.Value) }, ct);

    public Task<WalletSplitDto> SettleAsync(WalletSettlementInput input, CancellationToken ct = default) =>
        SendAsync<WalletSplitDto>(HttpMethod.Post, $"api/v1/wallets/{input.WalletId}/settlements",
            new { input.FromUserId, input.ToUserId, input.AmountMinor, input.Currency }, ct);

    public Task DeleteSettlementAsync(long walletId, long settlementId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/wallets/{walletId}/settlements/{settlementId}", null, ct);

    public Task<WalletDto> UpdateWalletSettingsAsync(long id, bool membersEditAll, CancellationToken ct = default) =>
        SendAsync<WalletDto>(HttpMethod.Put, $"api/v1/wallets/{id}/settings", new { MembersEditAll = membersEditAll }, ct);

    public Task<WalletDto> RegenerateWalletInviteAsync(long id, CancellationToken ct = default) =>
        SendAsync<WalletDto>(HttpMethod.Post, $"api/v1/wallets/{id}/invite", null, ct);

    public Task LeaveWalletAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"api/v1/wallets/{id}/leave", null, ct);

    public Task DeleteWalletAsync(long id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/wallets/{id}", null, ct);

    public Task RemoveWalletMemberAsync(long id, long memberUserId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"api/v1/wallets/{id}/members/{memberUserId}", null, ct);

    /// <summary>Members, this month's summary in <paramref name="currency"/> and the latest transactions.</summary>
    public async Task<WalletView> GetWalletViewAsync(long id, string currency, CancellationToken ct = default)
    {
        var detailsTask = GetAsync<WalletDetailsDto>($"api/v1/wallets/{id}", ct);
        var summaryTask = GetAsync<WalletSummaryDto>(
            $"api/v1/wallets/{id}/summary?mode=month&currency={Uri.EscapeDataString(currency)}", ct);
        var transactionsTask = GetAsync<List<WalletTransactionDto>>($"api/v1/wallets/{id}/transactions?limit=20", ct);

        await Task.WhenAll(detailsTask, summaryTask, transactionsTask);

        return new WalletView(
            detailsTask.Result ?? throw new InvalidOperationException("API returned an empty response."),
            summaryTask.Result ?? throw new InvalidOperationException("API returned an empty response."),
            transactionsTask.Result ?? []);
    }

    // About

    /// <summary>The API's build, to show next to the client's own.</summary>
    public async Task<VersionDto?> GetServerVersionAsync(CancellationToken ct = default) =>
        await GetAsync<VersionDto>("version", ct);

    // Helpers

    /// <summary>GET that reports failures as <see cref="ApiException"/> with the server's message.</summary>
    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await SendCoreAsync(HttpMethod.Get, url, null, ct);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
    }

    private async Task SendAsync(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        using var response = await SendCoreAsync(method, url, body, ct);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct,
        string? idempotencyKey = null)
    {
        using var response = await SendCoreAsync(method, url, body, ct, idempotencyKey);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct)
               ?? throw new InvalidOperationException("API returned an empty response.");
    }

    private async Task<HttpResponseMessage> SendCoreAsync(HttpMethod method, string url, object? body, CancellationToken ct,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType());

        if (idempotencyKey is not null)
            request.Headers.Add("Idempotency-Key", idempotencyKey);

        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
            return response;

        var details = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        throw new ApiException((int)response.StatusCode, ApiException.ExtractMessage(details));
    }
}

/// <summary>An API error with the server's message, suitable for showing in the UI.</summary>
public sealed class ApiException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    internal static string ExtractMessage(string body)
    {
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(body);
            var root = document.RootElement;

            // ProblemDetails (RFC 9457): "detail" holds the human-readable reason.
            if (root.TryGetProperty("detail", out var detail) && detail.GetString() is { Length: > 0 } reason)
                return reason;

            if (root.TryGetProperty("error", out var error) && error.GetString() is { } message)
                return message;

            if (root.TryGetProperty("title", out var title) && title.GetString() is { } problem)
                return problem;
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return string.IsNullOrWhiteSpace(body) ? "Request failed." : body;
    }
}
