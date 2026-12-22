using ExpensesBot.UI.Localization;
using ExpensesBot.UI.Models;
using ExpensesBot.UI.Services;

namespace ExpensesBot.UI.State;

/// <summary>
/// What the app shows, shared by its sections: the data, whose book is open, the error banner.
/// A section changes something through <see cref="RunAsync"/> and then asks for the reload its change
/// calls for; <see cref="Changed"/> re-renders the page with every section on it.
/// </summary>
public sealed class HomeState
{
    private const double MaxAmount = 1_000_000_000;

    private readonly ExpensesApiClient api;
    private readonly LanguageState language;
    private readonly TelegramService telegram;

    public HomeState(ExpensesApiClient api, LanguageState language, TelegramService telegram)
    {
        this.api = api;
        this.language = language;
        this.telegram = telegram;
        History = new HistoryFeed(api, this);
        Summary = new SummaryFeed(api, this);
    }

    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();

    public UiText T => language.Text;

    // What is open

    public string Tab { get; set; } = Tabs.Home;

    /// <summary>Whose entries the summary, charts and history show: a wallet's (every member's) or, when null, the user's own.</summary>
    public long? ViewWalletId { get; private set; }

    /// <summary>The entry being typed in the "add" sheet; kept while the sheet is closed.</summary>
    public TransactionFormModel Draft { get; private set; } = new();

    public HashSet<long> DraftTagIds { get; } = [];

    // Data

    public UserProfileDto Profile { get; private set; } = new(0, null, null, 0, 0);

    /// <summary>To tell the user's entries from other wallet members'; null when the profile couldn't be loaded.</summary>
    public long? CurrentUserId => Profile.Id > 0 ? Profile.Id : null;

    /// <summary>Display currency: totals, conversions and the history's ~ amounts.</summary>
    public string Currency => Profile.ShownIn;

    public HistoryFeed History { get; }
    public SummaryFeed Summary { get; }
    public List<CategoryDto> Categories { get; private set; } = [];
    public List<TagDto> Tags { get; private set; } = [];
    public List<WalletDto> Wallets { get; private set; } = [];
    public List<ExchangeRateDto> Rates { get; private set; } = [];
    public AccountsDto Accounts { get; private set; } = AccountsDto.Empty("AMD");
    public List<TransferDto> Transfers { get; private set; } = [];
    public CapitalDto Capital { get; private set; } = CapitalDto.Empty("AMD");
    public List<BudgetDto> Budgets { get; private set; } = [];
    public List<GoalDto> Goals { get; private set; } = [];
    public ReservesDto Reserves { get; private set; } = ReservesDto.Empty("AMD");
    public List<RecurringTransactionDto> Recurring { get; private set; } = [];
    public OnboardingDto? Onboarding { get; private set; }

    /// <summary>Heavier than the rest: loaded while the Reports tab is open.</summary>
    public ReportsDto? Reports { get; private set; }

    public int ReportMonths { get; private set; } = 12;

    /// <summary>Accounts an entry can be recorded to: any active one, personal or a wallet's.</summary>
    public List<AccountDto> UsableAccounts => Accounts.Accounts.Where(a => !a.IsArchived).ToList();

    /// <summary>The categories of the open book.</summary>
    public List<CategoryDto> BookCategories => Categories.InBook(ViewWalletId);

    // Running a change

    public bool Loading { get; private set; } = true;
    public bool Saving { get; private set; }
    public string? Error { get; private set; }

    public void ShowError(string? message)
    {
        Error = message;
        NotifyChanged();
    }

    /// <summary>Runs an API action with the saving flag set; an error goes to the banner. False when it failed.</summary>
    public async Task<bool> RunAsync(Func<Task> action, string errorPrefix)
    {
        Saving = true;
        ShowError(null);

        try
        {
            await action();
            await JsInterop.TryAsync(async () => await telegram.HapticAsync("success"));
            return true;
        }
        catch (Exception ex)
        {
            Error = T.WithReason(errorPrefix, ex);
            await JsInterop.TryAsync(async () => await telegram.HapticAsync("error"));
            return false;
        }
        finally
        {
            Saving = false;
            NotifyChanged();
        }
    }

    /// <summary>The same for an action with an answer: null when it failed.</summary>
    public async Task<TResult?> RunForAsync<TResult>(Func<Task<TResult?>> action, string errorPrefix) where TResult : class
    {
        TResult? result = null;
        await RunAsync(async () => { result = await action(); }, errorPrefix);
        return result;
    }

    /// <summary>Reads something a section shows on demand; null with the banner when it failed.</summary>
    public async Task<TResult?> TryLoadAsync<TResult>(Func<Task<TResult?>> load, string errorPrefix) where TResult : class
    {
        try
        {
            return await load();
        }
        catch (Exception ex)
        {
            ShowError(T.WithReason(errorPrefix, ex));
            return null;
        }
    }

    public bool TryGetAmount(double amount, out long amountMinor)
    {
        amountMinor = Money.ToMinor(amount);
        var problem = amountMinor <= 0 ? T.AmountMustBePositive
            : amount > MaxAmount ? T.AmountTooLarge
            : null;

        ShowError(problem);
        return problem is null;
    }

    /// <summary>False, with <paramref name="message"/> in the banner, when a required text is empty.</summary>
    public bool IsFilled(string? value, string message)
    {
        if (!string.IsNullOrWhiteSpace(value))
            return true;

        ShowError(message);
        return false;
    }

    // Loading

    /// <summary>The user's settings; the add form and the shown book start with their defaults.</summary>
    public async Task LoadProfileAsync()
    {
        Profile = await api.GetProfileAsync();
        Draft.Currency = Profile.RecordedIn;
        Draft.WalletId = Profile.DefaultWalletId;
        Draft.AccountId = Profile.DefaultAccountId;
        ViewWalletId = Profile.DefaultWalletId;
        language.Set(Profile.Language);
    }

    /// <summary>
    /// Reloads all data. Only the first load shows the placeholder: later reloads keep
    /// the panels mounted, so open forms and history filters survive a refresh.
    /// </summary>
    public async Task LoadAsync()
    {
        Error = null;

        try
        {
            // Requests are independent, so run them in parallel.
            await Task.WhenAll(
                ReloadCategoriesAsync(), History.FetchAsync(), Summary.FetchAsync(), FetchRecurringAsync(), ReloadBudgetsAsync(),
                ReloadGoalsAsync(), ReloadReservesAsync(), FetchTagsAsync(), FetchRatesAsync(), ReloadWalletsAsync(),
                ReloadAccountsAsync(), RefreshOnboardingAsync());

            // The wallet picked in the form may have been left or deleted.
            ForgetMissingWallets();
        }
        catch (Exception ex)
        {
            Error = T.WithReason(T.ErrorLoadData, ex);
        }
        finally
        {
            Loading = false;
            NotifyChanged();
        }
    }

    /// <summary>Nothing can be loaded: the API doesn't know who is asking.</summary>
    public void StopLoading()
    {
        Loading = false;
        NotifyChanged();
    }

    // Targeted reloads: after a change, ask only for what it can affect.

    /// <summary>
    /// After transactions change: the history, the summary and what is computed from
    /// transactions (budget spending, goal savings, balances). Categories, tags, wallets and rates stay.
    /// </summary>
    public Task ReloadTransactionDataAsync() =>
        Task.WhenAll(History.ReloadAsync(), Summary.ReloadAsync(), ReloadBudgetsAsync(), ReloadGoalsAsync(), ReloadAccountsAsync(),
            ReloadShownReportsAsync(), RefreshOnboardingAsync());

    /// <summary>Balances change with every entry recorded to an account, and with transfers.</summary>
    public async Task ReloadAccountsAsync()
    {
        var accounts = api.GetAccountsAsync(Currency);
        var transfers = api.GetTransfersAsync();
        var capital = api.GetCapitalAsync(Currency, ViewWalletId);
        await Task.WhenAll(accounts, transfers, capital);

        (Accounts, Transfers, Capital) = (accounts.Result, transfers.Result, capital.Result);
    }

    /// <summary>The net worth of the shown book: personal, or a wallet's.</summary>
    public async Task ReloadCapitalAsync()
    {
        Capital = await api.GetCapitalAsync(Currency, ViewWalletId);
        await RefreshOnboardingAsync();
    }

    public async Task ReloadRecurringAsync()
    {
        await FetchRecurringAsync();
        await RefreshOnboardingAsync();
    }

    public async Task ReloadCategoriesAsync() => Categories = await api.GetCategoriesAsync();

    public async Task ReloadBudgetsAsync() => Budgets = await api.GetBudgetsAsync();

    public async Task ReloadGoalsAsync() => Goals = await api.GetGoalsAsync();

    public async Task ReloadReservesAsync() => Reserves = await api.GetReservesAsync();

    public async Task ReloadWalletsAsync() => Wallets = await api.GetWalletsAsync();

    public async Task ReloadReportsAsync()
    {
        try
        {
            Reports = await api.GetReportsAsync(Currency, ViewWalletId, ReportMonths);
            NotifyChanged();
        }
        catch (Exception ex)
        {
            ShowError(T.WithReason(T.ErrorLoadReports, ex));
        }
    }

    public Task ChangeReportMonthsAsync(int months)
    {
        ReportMonths = months;
        return ReloadReportsAsync();
    }

    private Task ReloadShownReportsAsync() => Tab == Tabs.Reports ? ReloadReportsAsync() : Task.CompletedTask;

    private async Task FetchRecurringAsync() => Recurring = await api.GetRecurringTransactionsAsync();

    private async Task FetchTagsAsync() => Tags = await api.GetTagsAsync();

    private async Task FetchRatesAsync() => Rates = await api.GetExchangeRatesAsync();

    // Whose book is shown

    /// <summary>
    /// "👤 Mine" or "👥 Family": the summary, charts and history switch to it,
    /// and the add form records there unless another wallet is picked in it.
    /// </summary>
    public Task ChangeViewAsync(long? walletId)
    {
        ViewWalletId = walletId;
        Draft.CategoryId = Categories.TwinIn(Draft.CategoryId, walletId);
        Draft.WalletId = walletId;
        return ReloadViewAsync();
    }

    private Task ReloadViewAsync() =>
        Task.WhenAll(Summary.ReloadAsync(), History.ReloadAsync(), ReloadCapitalAsync(), ReloadShownReportsAsync());

    /// <summary>
    /// The first wallet a user creates or joins becomes their default on the server;
    /// pick it up so the add form starts there too.
    /// </summary>
    public async Task ReloadAfterJoiningAsync()
    {
        await ReloadWalletsAsync();

        var previous = Profile.DefaultWalletId;
        Profile = Profile with { DefaultWalletId = (await api.GetProfileAsync()).DefaultWalletId };
        if (Draft.WalletId == previous)
            Draft.WalletId = Profile.DefaultWalletId;
    }

    /// <summary>After leaving or deleting a wallet: its entries became personal, and it may have been the one shown.</summary>
    public async Task ReloadAfterLeavingAsync()
    {
        await ReloadWalletsAsync();
        ForgetMissingWallets();
        await ReloadViewAsync();
    }

    /// <summary>A wallet that was left or deleted can't stay picked in the form or as the default.</summary>
    private void ForgetMissingWallets()
    {
        long? Existing(long? walletId) => Wallets.Any(w => w.Id == walletId) ? walletId : null;

        Draft.WalletId = Existing(Draft.WalletId);
        Profile = Profile with { DefaultWalletId = Existing(Profile.DefaultWalletId) };
        ViewWalletId = Existing(ViewWalletId);
    }

    // The add form and the profile

    /// <summary>A clean form for the next entry of the same kind.</summary>
    public void StartNextDraft()
    {
        DraftTagIds.Clear();
        Draft = new TransactionFormModel
        {
            Currency = Draft.Currency, Type = Draft.Type, WalletId = Draft.WalletId, AccountId = Draft.AccountId
        };
    }

    /// <summary>Settings saved on the server, which the app follows from now on.</summary>
    public void UpdateProfile(Func<UserProfileDto, UserProfileDto> change) => Profile = change(Profile);

    /// <summary>The display currency changed: every total is asked for again.</summary>
    public Task ReloadTotalsAsync() =>
        Task.WhenAll(Summary.ReloadAsync(), History.ReloadAsync(), ReloadAccountsAsync(), ReloadShownReportsAsync());

    // First steps

    /// <summary>Asked again after changes while some step is left, so a step ticks as soon as it's done.</summary>
    public async Task RefreshOnboardingAsync()
    {
        if (Onboarding is { } shown && (shown.Hidden || shown.Steps.All(s => s.Done)))
            return;

        try
        {
            Onboarding = await api.GetOnboardingAsync();
        }
        catch (Exception)
        {
            // The checklist is a hint: without it the app works the same.
        }
    }

    public async Task HideOnboardingAsync() =>
        Onboarding = await TryLoadAsync<OnboardingDto>(async () => await api.SetOnboardingHiddenAsync(true), T.OnboardingHide) ?? Onboarding;
}
