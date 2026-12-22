using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Localization;
using ExpensesBot.UI.Models;
using ExpensesBot.UI.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.UI.Tests.Components;

public class SummaryCardTests : BunitContext
{
    private static UserSummaryDto Summary(string currency = "AMD") => new(
        ByCategory: [],
        ByPeriod: [],
        TotalsByCurrency: new Dictionary<string, long> { ["AMD"] = 100_000 },
        TotalTransactions: 5,
        AveragePerDay: 3_333,
        ProjectedMonthly: 100_000,
        Mode: "month",
        DaysInPeriod: 30,
        TotalIncomeMinor: 250_000,
        TotalExpenseMinor: 100_000,
        BalanceMinor: 150_000,
        Currency: currency);

    [Fact]
    public void RendersBalanceIncomeAndExpense_InSummaryCurrency()
    {
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary("USD"))
            .Add(x => x.SummaryMode, "all"));

        cut.Find(".summary-card__balance-amount").TextContent.Should().Contain("USD");
        cut.Find(".summary-card__total--income").TextContent.Should().Contain("+").And.Contain("USD");
        cut.Find(".summary-card__total--expense").TextContent.Should().Contain("-").And.Contain("USD");
    }

    [Fact]
    public void Numbers_FollowTheLanguage()
    {
        (1_234_567.5m).ToString("N2", UiText.En.Numbers).Should().Be("1,234,567.50");
        (1_234_567.5m).ToString("N2", UiText.Ru.Numbers).Should().Be("1\u00A0234\u00A0567,50");
        UiText.Ru.Number(30.84, "0.#").Should().Be("30,8");
    }

    [Fact]
    public void EmptyPeriod_ShowsZeroWithoutSigns()
    {
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary() with { TotalIncomeMinor = 0, TotalExpenseMinor = 0, BalanceMinor = 0 })
            .Add(x => x.SummaryMode, "month"));

        cut.Find(".summary-card__total--income .summary-card__amount").TextContent.Trim().Should().Be("0.00 AMD");
        cut.Find(".summary-card__total--expense .summary-card__amount").TextContent.Trim().Should().Be("0.00 AMD");
    }

    [Fact]
    public void Month_ShowsDateRangeAndProjection()
    {
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "month")
            .Add(x => x.Today, new DateTime(2026, 10, 16)));

        cut.Find(".summary-card__range").TextContent.Should().Contain("1 Oct – 16 Oct 2026").And.Contain("5 transactions");
        cut.Find(".summary-card__stats").TextContent.Should().Contain("Projected spending this month");
    }

    [Fact]
    public void InRussian_UsesRussianDatesAndPlurals()
    {
        var cut = Render<SummaryCard>(p => p
            .AddCascadingValue(UiText.Ru)
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "month")
            .Add(x => x.Today, new DateTime(2026, 10, 16)));

        cut.Find(".summary-card__range").TextContent.Should().Contain("1 окт – 16 окт 2026").And.Contain("5 операций");
        cut.Find(".summary-card__stats").TextContent.Should().Contain("Прогноз расходов на месяц");
    }

    [Fact]
    public void PastMonth_ShowsTheWholeMonth_WithoutAProjection()
    {
        DateTime? picked = null;
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "month")
            .Add(x => x.Month, new DateTime(2026, 9, 1))
            .Add(x => x.Today, new DateTime(2026, 10, 16))
            .Add(x => x.OnMonthChanged, (DateTime month) => picked = month));

        cut.Find(".summary-card__month-title").TextContent.Should().Be("September 2026");
        cut.Find(".summary-card__range").TextContent.Should().Contain("1 Sep – 30 Sep 2026");
        cut.Find(".summary-card__stats").TextContent.Should().NotContain("Projected");

        cut.Find("button[aria-label='Previous month']").Click();
        picked.Should().Be(new DateTime(2026, 8, 1));
    }

    [Fact]
    public void CurrentMonth_CannotStepIntoTheFuture()
    {
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "month")
            .Add(x => x.Today, new DateTime(2026, 10, 16)));

        cut.Find("button[aria-label='Next month']").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ActivePeriod_IsHighlighted()
    {
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "30days"));

        cut.Find(".summary-card__periods button.active").TextContent.Should().Contain("30 days");
    }

    [Fact]
    public void ClickingPeriodRaisesCallback()
    {
        string? selected = null;
        var cut = Render<SummaryCard>(p => p
            .Add(x => x.Summary, Summary())
            .Add(x => x.SummaryMode, "month")
            .Add(x => x.OnModeChanged, (string mode) => selected = mode));

        cut.FindAll(".summary-card__periods button")[2].Click();

        selected.Should().Be("all");
    }
}

public class TransactionListTests : BunitContext
{
    private static readonly List<CategoryDto> Categories = [new(5, "Food", "🍔", false), new(6, "Taxi", "🚕", false)];

    private static List<TransactionDto> Transactions() =>
    [
        new(1, 10_000, "AMD", 5, "Food", DateTime.UtcNow, DateTime.UtcNow, "Lunch", TransactionType.Expense),
        new(2, 20_000, "USD", null, null, DateTime.UtcNow, DateTime.UtcNow, "Salary", TransactionType.Income)
    ];

    private IRenderedComponent<TransactionList> RenderList(
        Action<ComponentParameterCollectionBuilder<TransactionList>>? configure = null)
    {
        var transactions = Transactions();

        return Render<TransactionList>(p =>
        {
            p.Add(x => x.Transactions, transactions)
             .Add(x => x.Categories, Categories)
             .Add(x => x.SelectedCurrency, "AMD");
            configure?.Invoke(p);
        });
    }

    [Fact]
    public void RendersRows()
    {
        RenderList().FindAll(".transaction-row").Should().HaveCount(2);
    }

    [Fact]
    public void ShowsEmptyState_WhenNoTransactions()
    {
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, new List<TransactionDto>()));

        cut.Markup.Should().Contain("Nothing here yet");
    }

    [Fact]
    public void CategoryFilter_AsksForThatCategory()
    {
        HistoryFilter? requested = null;
        var cut = RenderList(p => p.Add(x => x.OnFilterChanged, (HistoryFilter f) => requested = f));

        cut.Pick(0, ".filter-bar .picker", "5");

        requested.Should().Be(new HistoryFilter(CategoryId: 5));
    }

    [Fact]
    public void OtherMembersEntries_ShowTheirNameAndCantBeEdited()
    {
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, new List<TransactionDto>
            {
                new(1, 10_000, "AMD", 5, "Food", DateTime.UtcNow, DateTime.UtcNow, "Lunch", TransactionType.Expense, AuthorId: 7),
                new(2, 5_000, "AMD", 99, "Еда", DateTime.UtcNow, DateTime.UtcNow, "Хлеб", TransactionType.Expense,
                    AuthorId: 8, AuthorName: "Арина", CategoryIcon: "🥖")
            })
            .Add(x => x.Categories, Categories)
            .Add(x => x.CurrentUserId, 7));

        var rows = cut.FindAll(".transaction-row");
        rows[0].QuerySelectorAll(".row-actions").Should().HaveCount(1);
        rows[1].QuerySelectorAll("button").Should().BeEmpty("only the author edits or deletes an entry");

        rows[0].QuerySelector(".row-actions")!.Click();
        cut.FindAll(".action-list button").Select(b => b.GetAttribute("title")).Should().Equal("Edit", "Delete");
        rows[1].QuerySelector(".transaction-row__author")!.TextContent.Should().Be("Арина");
        rows[1].QuerySelector(".transaction-row__icon")!.TextContent.Should().Be("🥖", "the author's category icon");
    }

    [Fact]
    public void OtherMembersEntries_CanBeFixed_WhenTheWalletAllowsIt()
    {
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, new List<TransactionDto>
            {
                new(2, 5_000, "AMD", null, null, DateTime.UtcNow, DateTime.UtcNow, "Хлеб", TransactionType.Expense,
                    WalletId: 3, AuthorId: 8, AuthorName: "Арина")
            })
            .Add(x => x.Wallets, [new WalletDto(3, "Семья", "Member", 2, null, DateTime.UtcNow, MembersEditAll: true)])
            .Add(x => x.CurrentUserId, 7));

        cut.Find(".transaction-row").QuerySelectorAll(".row-actions").Should().HaveCount(1);
        cut.Find(".transaction-row__author").TextContent.Should().Be("Арина");
    }

    [Fact]
    public void Search_AsksTheApiAfterAPauseInTyping()
    {
        var requests = new List<HistoryFilter>();
        var cut = RenderList(p => p.Add(x => x.OnFilterChanged, (HistoryFilter f) => requests.Add(f)));

        cut.Find(".filter-bar input").Input("sa");
        cut.Find(".filter-bar input").Input("sal");

        // The debounce runs on a real timer: allow for a busy machine running all test projects at once.
        cut.WaitForAssertion(() => requests.Should().ContainSingle().Which.Search.Should().Be("sal"), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Sort_AsksForTheNewOrder()
    {
        HistoryFilter? requested = null;
        var cut = RenderList(p => p.Add(x => x.OnFilterChanged, (HistoryFilter f) => requested = f));

        cut.Pick(1, ".filter-bar .picker", "amount-asc");

        requested!.Sort.Should().Be("amount-asc");
    }

    [Fact]
    public void TagFilter_AddsAndClearsTags()
    {
        var tags = new List<TagDto> { new(30, "отпуск", "#36A2EB", DateTime.UtcNow), new(31, "работа", "#FF6384", DateTime.UtcNow) };
        HistoryFilter? requested = null;
        var cut = RenderList(p => p
            .Add(x => x.Tags, tags)
            .Add(x => x.OnFilterChanged, (HistoryFilter f) => requested = f));

        cut.FindAll(".filter-bar__tags .tag-chip")[0].Click();
        requested!.Tags.Should().Equal(30);

        // The parent reloads with the new filter; a second tag widens it.
        cut.Render(p => p.Add(x => x.Filter, requested));
        cut.FindAll(".filter-bar__tags .tag-chip")[1].Click();
        requested.Tags.Should().Equal(30, 31);

        cut.Render(p => p.Add(x => x.Filter, requested));
        cut.Find(".filter-bar__tags button[title='Clear tags']").Click();
        requested.Tags.Should().BeEmpty();
    }

    [Fact]
    public void WithoutTags_NoTagFilterIsShown()
    {
        RenderList().FindAll(".filter-bar__tags").Should().BeEmpty();
    }

    [Fact]
    public void NoMatches_ShowsNothingFound()
    {
        var cut = Render<TransactionList>(p => p
            .Add(x => x.Transactions, new List<TransactionDto>())
            .Add(x => x.Filter, new HistoryFilter(Search: "no such note")));

        cut.Markup.Should().Contain("Nothing found");
    }

    [Fact]
    public void ShowMore_IsOfferedWhileMorePagesExist()
    {
        var loadMore = 0;
        var cut = RenderList(p => p
            .Add(x => x.HasMore, true)
            .Add(x => x.OnLoadMore, () => loadMore++));

        cut.Find(".history__more").Click();

        loadMore.Should().Be(1);
        RenderList().FindAll(".history__more").Should().BeEmpty();
    }

    [Fact]
    public void ConvertsForeignCurrencyUsingApiRates()
    {
        var cut = RenderList(p => p.Add(x => x.Rates,
            new List<ExchangeRateDto> { new("USD", "AMD", 400m, DateTime.UtcNow) }));

        // 200.00 USD → ~80 000.00 AMD
        cut.FindAll(".transaction-row__converted").Should().ContainSingle()
            .Which.TextContent.Should().Contain("AMD");
    }

    [Fact]
    public void WithoutRates_DoesNotShowMadeUpConversion()
    {
        RenderList().FindAll(".transaction-row__converted").Should().BeEmpty();
    }
}

public class EditModalTests : BunitContext
{
    [Fact]
    public void EditingFieldsUpdatesTheParentForm()
    {
        var form = new TransactionFormModel { Amount = 100, Currency = "AMD", Note = "Lunch" };
        var saved = false;

        var cut = Render<EditModal>(p => p
            .Add(x => x.Form, form)
            .Add(x => x.Categories, new List<CategoryDto> { new(5, "Food", "🍔", false) })
            .Add(x => x.OnSave, () => saved = true));

        cut.Find("input#edit-amount").Change("250");
        cut.Find("input#edit-note").Change("Dinner");
        cut.Find("form").Submit();

        // The parent reads these values on save — the old modal kept a private copy.
        form.Amount.Should().Be(250);
        form.Note.Should().Be("Dinner");
        saved.Should().BeTrue();
    }

    [Fact]
    public void TypeToggleSwitchesToIncome()
    {
        var form = new TransactionFormModel { Amount = 100 };

        var cut = Render<EditModal>(p => p.Add(x => x.Form, form));
        cut.FindAll(".type-toggle button")[1].Click();

        form.Type.Should().Be(TransactionType.Income);
    }

    [Fact]
    public void DateAndTagsAreEditable()
    {
        var form = new TransactionFormModel { Amount = 100, Date = new DateTime(2026, 10, 20), TagIds = [1] };

        var cut = Render<EditModal>(p => p
            .Add(x => x.Form, form)
            .Add(x => x.Tags, new List<TagDto> { new(1, "food", "#36A2EB", DateTime.UtcNow), new(2, "trip", "#FF6384", DateTime.UtcNow) }));

        cut.Find("input#edit-date").Change("2026-10-03");
        cut.FindAll(".tag-chip")[0].Click();
        cut.FindAll(".tag-chip")[1].Click();

        form.Date.Should().Be(new DateTime(2026, 10, 3));
        form.TagIds.Should().BeEquivalentTo([2L]);
    }
}

public class CurrencySelectTests : BunitContext
{
    [Fact]
    public void ListsSupportedCurrencies_AndRaisesValueChanged()
    {
        string? selected = null;
        var cut = Render<CurrencySelect>(p => p
            .Add(x => x.Value, "AMD")
            .Add(x => x.ValueChanged, (string value) => selected = value));

        cut.PickerLabels(".picker").Should().Equal(Money.Currencies);
        cut.Find("button.picker__option--selected").GetAttribute("data-value").Should().Be("AMD");

        cut.Find("button.picker__option[data-value='USD']").Click();

        selected.Should().Be("USD");
    }
}

public class CategorySelectTests : BunitContext
{
    private static readonly List<CategoryDto> Categories =
        [new(1, "Food", "🍔", false), new(2, "Old", "📦", true)];

    [Fact]
    public void HidesArchivedCategories_UnlessSelected()
    {
        var cut = Render<CategorySelect>(p => p.Add(x => x.Categories, Categories));
        cut.PickerLabels(".picker").Should().HaveCount(2); // empty option + Food

        cut = Render<CategorySelect>(p => p.Add(x => x.Categories, Categories).Add(x => x.Value, 2L));
        cut.Find(".picker__label").TextContent.Should().Contain("Old");
        cut.PickerLabels(".picker").Should().HaveCount(3);
    }

    [Fact]
    public void EmptyOption_RaisesNull()
    {
        long? selected = 1;
        var cut = Render<CategorySelect>(p => p
            .Add(x => x.Categories, Categories)
            .Add(x => x.Value, 1L)
            .Add(x => x.ValueChanged, (long? id) => selected = id));

        cut.Pick(".picker", "");

        selected.Should().BeNull();
        cut.FindAll(".picker__options").Should().BeEmpty("choosing closes the sheet");
    }
}

public class DeleteAccountModalTests : BunitContext
{
    [Fact]
    public void DeleteButton_IsEnabledOnlyAfterTypingConfirmWord()
    {
        var confirmed = false;
        var cut = Render<DeleteAccountModal>(p => p.Add(x => x.OnConfirm, () => confirmed = true));

        var deleteButton = () => cut.Find(".btn--danger");
        deleteButton().HasAttribute("disabled").Should().BeTrue();

        cut.Find("#delete-confirm-input").Input("DELETE");
        deleteButton().HasAttribute("disabled").Should().BeFalse();

        deleteButton().Click();
        confirmed.Should().BeTrue();
    }
}

public class GoalsTests : BunitContext
{
    [Fact]
    public void Contribution_IsConfirmedInTheGoalsCurrency()
    {
        var confirm = JSInterop.Setup<bool>("telegramApp.confirm", _ => true);
        confirm.SetResult(true);

        GoalContribution? contribution = null;
        var goal = new GoalDto(7, "Phone", 50_000, "USD", 3, "Phone", "🎯", null, 0, 0, true, DateTime.UtcNow);

        var cut = Render<Goals>(p => p
            .Add(x => x.Items, new List<GoalDto> { goal })
            .Add(x => x.OnContribute, (GoalContribution c) => contribution = c));

        cut.Find(".card__contribute input").Change("12.5");
        cut.Find(".card__contribute button").Click();

        confirm.Invocations.Should().ContainSingle()
            .Which.Arguments[0].Should().BeOfType<string>().Which.Should().Contain("USD");
        contribution.Should().Be(new GoalContribution(7, 1250));
    }
}

public class CategoryManagerTests : BunitContext
{
    [Fact]
    public void Rename_OpensTheFormWithTheCategory_AndSavesIt()
    {
        (long Id, string Name)? saved = null;
        var cut = Render<CategoryManager>(p => p
            .Add(x => x.Categories, new List<CategoryDto> { new(5, "Food", "🍔", false) })
            .Add(x => x.OnUpdate, (long id, NewCategoryForm form) =>
            {
                saved = (id, form.Name);
                return Task.FromResult(true);
            }));

        cut.Find("button[title='Manage categories']").Click();
        cut.Find(".row-actions").Click();
        cut.Find("button[title='Rename']").Click();
        cut.Find("input#cat-name").GetAttribute("value").Should().Be("Food");

        cut.Find("input#cat-name").Change("Groceries");
        cut.Find("form").Submit();

        saved.Should().Be((5L, "Groceries"));
        cut.FindAll("form").Should().BeEmpty();
    }
}

public class RecurringTransactionsTests : BunitContext
{
    [Fact]
    public void Edit_OpensTheFormWithTheRule_AndSavesIt()
    {
        (long Id, RecurringTransactionForm Form)? saved = null;
        var rule = new RecurringTransactionDto(9, 150_000, "AMD", null, null, "Rent", "Monthly",
            new DateOnly(2026, 1, 15), new DateOnly(2026, 12, 15), 30, null, new DateOnly(2028, 6, 15), 19,
            11, DateTime.UtcNow, true, DateTime.UtcNow);
        var cut = Render<RecurringTransactions>(p => p
            .Add(x => x.Items, new List<RecurringTransactionDto> { rule })
            .Add(x => x.OnUpdate, (long id, RecurringTransactionForm form) =>
            {
                saved = (id, form);
                return Task.FromResult(true);
            }));

        cut.Find(".row-actions").Click();
        cut.Find("button[title='Edit']").Click();
        cut.Find("input#rec-amount").GetAttribute("value").Should().Be("1500");

        cut.Pick("#rec-pattern", "Weekly");
        cut.Find("form").Submit();

        saved!.Value.Id.Should().Be(9);
        saved.Value.Form.Pattern.Should().Be("Weekly");
        saved.Value.Form.Note.Should().Be("Rent");
        saved.Value.Form.MaxOccurrences.Should().Be(30, "the rule ends after 30 payments");
        saved.Value.Form.Start.Should().Be(new DateOnly(2026, 1, 15));
    }

    [Fact]
    public void Row_ShowsTheDay_TheNextPaymentAndHowManyAreLeft()
    {
        var rule = new RecurringTransactionDto(9, 150_000, "AMD", null, null, "Loan", "Monthly",
            new DateOnly(2026, 1, 15), new DateOnly(2026, 12, 15), 30, null, new DateOnly(2028, 6, 15), 19,
            11, DateTime.UtcNow, true, DateTime.UtcNow);
        var cut = Render<RecurringTransactions>(p => p.Add(x => x.Items, new List<RecurringTransactionDto> { rule }));

        cut.Markup.Should().Contain("Monthly on the 15th").And.Contain("19 of 30 left").And.Contain("until 15 Jun 2028");
    }

    [Fact]
    public void NewRule_EndingAfterACount_SendsTheCount()
    {
        RecurringTransactionForm? created = null;
        var cut = Render<RecurringTransactions>(p => p
            .Add(x => x.OnCreate, form => { created = form; return Task.FromResult(true); }));

        cut.Find("button[title='New recurring payment']").Click();
        cut.Find("input#rec-amount").Change("25000");
        cut.FindAll(".segmented button")[1].Click();
        cut.Find("input#rec-count").Change("30");
        cut.Find("form").Submit();

        created!.MaxOccurrences.Should().Be(30);
        created.EndDateOnly.Should().BeNull();
    }
}

public class ProfileTests : BunitContext
{
    [Fact]
    public void Header_OnlyOpensHelpAndTheProfile()
    {
        var opened = false;
        var cut = Render<AppHeader>(p => p
            .Add(x => x.Currency, "USD")
            .Add(x => x.OnProfile, () => opened = true));

        cut.FindAll(".app-header__actions button").Should().HaveCount(2);
        cut.Find("button[aria-label='Profile']").TextContent.Should().Contain("USD");
        cut.Find("button[aria-label='Profile']").Click();

        opened.Should().BeTrue();
    }

    [Fact]
    public void Profile_HoldsCurrencyDataAndAccountDeletion()
    {
        Services.AddScoped<TelegramService>();
        string? shownIn = null;
        string? recordedIn = null;
        var exported = false;
        var deleteRequested = false;
        var cut = Render<ProfileModal>(p => p
            .Add(x => x.DisplayCurrency, "AMD")
            .Add(x => x.EntryCurrency, "AMD")
            .Add(x => x.OnDisplayCurrencyChanged, (string value) => shownIn = value)
            .Add(x => x.OnEntryCurrencyChanged, (string value) => recordedIn = value)
            .Add(x => x.OnExport, () => exported = true)
            .Add(x => x.OnDeleteAccount, () => deleteRequested = true));

        cut.Pick("#profile-display-currency", "USD");
        cut.Pick("#profile-entry-currency", "RUB");
        cut.Find("button:contains('Export CSV')").Click();
        cut.Find("button:contains('Delete account')").Click();

        shownIn.Should().Be("USD");
        recordedIn.Should().Be("RUB");
        exported.Should().BeTrue();
        deleteRequested.Should().BeTrue();
    }
}

public class AboutTests : BunitContext
{
    public AboutTests() => Services.AddScoped<TelegramService>();

    [Fact]
    public void Profile_ShowsVersions_AndLinksToTheRepositoryAndIssues()
    {
        var opened = new List<string>();
        JSInterop.SetupVoid("telegramApp.openLink", invocation =>
        {
            opened.Add((string)invocation.Arguments[0]!);
            return true;
        });

        var cut = Render<ProfileModal>(p => p
            .Add(x => x.LoadServerVersion, () => Task.FromResult<VersionDto?>(new VersionDto("1.0.0", "228c06695e20da1fb4f2883aca9ddac739c9c478"))));

        cut.Find(".about__version").TextContent.Should().Contain($"App {AppInfo.Client.Version}").And.Contain("Server 1.0.0 · 228c066");
        cut.Find(".about__version a[href$='228c06695e20da1fb4f2883aca9ddac739c9c478']").Should().NotBeNull();
        cut.Markup.Should().Contain("open source");

        cut.Find("a:contains('Issues on GitHub')").Click();
        opened.Should().Equal("https://github.com/RunoLight/ExpensesBot/issues");
    }

    [Fact]
    public void UnreachableServer_LeavesOnlyTheAppVersion()
    {
        var cut = Render<ProfileModal>();

        cut.Find(".about__version").TextContent.Should().NotContain("Server");
    }
}

public class CategoryBookTests
{
    private static readonly List<CategoryDto> All =
    [
        new(1, "Groceries", "🛒", false),
        new(2, "groceries", "🛒", false, WalletId: 3),
        new(3, "Cat", "🐈", false)
    ];

    [Fact]
    public void MovingToAnotherBook_KeepsTheCategoryByName()
    {
        All.InBook(3).Select(c => c.Id).Should().Equal(2);
        All.TwinIn(1, 3).Should().Be(2);
        All.TwinIn(2, null).Should().Be(1);
        All.TwinIn(3, 3).Should().BeNull("the wallet has no such category yet");
        All.TwinIn(1, null).Should().Be(1);
    }
}

public class AccountsTests : BunitContext
{
    private static readonly List<AccountDto> All =
    [
        new(1, "Ameria card", "card", "AMD", 0, 150_000_00, 150_000_00, false, null),
        new(2, "Dollars", "cash", "USD", 0, 500_00, 190_000_00, false, null),
        new(3, "Old card", "card", "AMD", 0, 0, 0, true, null)
    ];

    [Fact]
    public void ShowsBalancesAndTheTotalOfActiveAccounts()
    {
        var cut = Render<Accounts>(p => p
            .Add(x => x.Items, All)
            .Add(x => x.AllAccounts, All)
            .Add(x => x.DisplayCurrency, "AMD"));

        cut.Find(".accounts__total strong").TextContent.Should().Be($"{Money.Format(340_000_00)} AMD", "the archived one isn't counted");
        cut.FindAll(".list-row").Should().HaveCount(3);
        cut.Markup.Should().Contain($"≈ {Money.Format(190_000_00)} AMD", "a foreign balance shows its value in the display currency");
    }

    [Fact]
    public void Exchange_AsksForTheReceivedAmount_AndSendsTheTransfer()
    {
        TransferForm? sent = null;
        var cut = Render<Accounts>(p => p
            .Add(x => x.Items, All)
            .Add(x => x.AllAccounts, All)
            .Add(x => x.OnTransfer, form =>
            {
                sent = form;
                return Task.FromResult(true);
            }));

        cut.Find("button[title='Transfer between accounts']").Click();
        cut.Pick("#transfer-from", "2");
        cut.Pick("#transfer-to", "1");
        cut.Find("#transfer-amount").Change("100");
        cut.Find("#transfer-received").Change("38500");
        cut.Find("form").Submit();

        sent.Should().NotBeNull();
        (sent!.FromAccountId, sent.ToAccountId, sent.Amount, sent.ReceivedAmount).Should().Be((2L, 1L, 100d, 38500d));
        cut.FindAll("#transfer-from").Should().BeEmpty("the form closes after a successful transfer");
    }

    [Fact]
    public void TransfersWithTheSameIdsAsAccounts_RenderAndUpdate()
    {
        var cut = Render<Accounts>(p => p
            .Add(x => x.Items, All)
            .Add(x => x.AllAccounts, All)
            .Add(x => x.Transfers, [new TransferDto(1, 2, 1, 100_00, 38_500_00, null, DateTime.UtcNow)]));

        // Re-rendering diffs keyed rows: duplicate keys among siblings would throw here.
        cut.FindAll(".row-actions")[0].Click();
        cut.Find("button[title='Reconcile with the bank']").Click();

        cut.Find(".accounts__transfers").TextContent.Should().Contain("Dollars → Ameria card");
    }

    [Fact]
    public void Reconcile_SendsTheBankBalance()
    {
        AccountReconcile? sent = null;
        var cut = Render<Accounts>(p => p
            .Add(x => x.Items, All)
            .Add(x => x.AllAccounts, All)
            .Add(x => x.OnReconcile, r =>
            {
                sent = r;
                return Task.FromResult(true);
            }));

        cut.FindAll(".row-actions")[0].Click();
        cut.Find("button[title='Reconcile with the bank']").Click();
        cut.Find("#reconcile-amount").Change("149000");
        cut.Find("form.account-reconcile").Submit();

        sent.Should().Be(new AccountReconcile(1, 149_000_00));
    }
}

public class ContextSwitchTests : BunitContext
{
    private static readonly List<WalletDto> Wallets = [new(3, "Семья", "Owner", 2, "ABCD2345", DateTime.UtcNow)];

    [Fact]
    public void WithoutWallets_IsHidden()
    {
        Render<ContextSwitch>().Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void PicksAWalletOrMine()
    {
        var picks = new List<long?>();
        var cut = Render<ContextSwitch>(p => p
            .Add(x => x.Wallets, Wallets)
            .Add(x => x.Selected, 3)
            .Add(x => x.OnSelected, (long? id) => picks.Add(id)));

        cut.Find("button.active").TextContent.Should().Contain("Семья");
        cut.Find("button.active").Click();
        cut.Find("button:contains('Mine')").Click();

        picks.Should().Equal([null], "picking the shown one again does nothing");
    }
}

public class FeedbackTests : BunitContext
{
    [Fact]
    public void SendsKindAndText_ThenThanks()
    {
        (string Kind, string Text)? sent = null;
        var cut = Render<FeedbackModal>(p => p
            .Add(x => x.OnSend, (kind, text) =>
            {
                sent = (kind, text);
                return Task.FromResult<string?>(null);
            }));

        cut.Find("button:contains('Send')").HasAttribute("disabled").Should().BeTrue("nothing written yet");

        cut.Find("button:contains('Problem')").Click();
        cut.Find("textarea#feedback-text").Input("  The chart is empty  ");
        cut.Find("button:contains('Send')").Click();

        sent.Should().Be(("problem", "The chart is empty"));
        cut.Find(".feedback__thanks").TextContent.Should().Contain("Thank you");
    }

    [Fact]
    public void Error_StaysInTheDialog()
    {
        var cut = Render<FeedbackModal>(p => p
            .Add(x => x.OnSend, (_, _) => Task.FromResult<string?>("Couldn't send: offline")));

        cut.Find("textarea#feedback-text").Input("idea");
        cut.Find("button:contains('Send')").Click();

        cut.Find(".warning-text").TextContent.Should().Be("Couldn't send: offline");
        cut.FindAll(".feedback__thanks").Should().BeEmpty();
    }
}

public class BudgetsTests : BunitContext
{
    [Fact]
    public void EditButton_PrefillsTheFormAndSavesThroughOnUpdate()
    {
        var budget = new BudgetDto(9, 50_000, "USD", null, null, null,
            new DateTime(2026, 10, 1), new DateTime(2026, 10, 31, 23, 59, 59), true, 0, 0);

        (long Id, BudgetForm Form)? updated = null;
        var created = false;

        var cut = Render<Budgets>(p => p
            .Add(x => x.Items, new List<BudgetDto> { budget })
            .Add(x => x.OnCreate, _ => { created = true; return Task.FromResult(true); })
            .Add(x => x.OnUpdate, (id, form) => { updated = (id, form); return Task.FromResult(true); }));

        cut.Find(".row-actions").Click();
        cut.Find("button[title='Edit']").Click();

        cut.Find("#budget-amount").GetAttribute("value").Should().Be("500");
        cut.Find("button[type='submit']").TextContent.Should().Contain("Save");

        cut.Find("#budget-amount").Change("750");
        cut.Find("form").Submit();

        created.Should().BeFalse();
        updated.Should().NotBeNull();
        updated!.Value.Id.Should().Be(9);
        updated.Value.Form.Amount.Should().Be(750);
        updated.Value.Form.Currency.Should().Be("USD");
        updated.Value.Form.EndDate.Should().Be(new DateTime(2026, 10, 31));
        updated.Value.Form.Period.Should().Be("custom");
    }

    [Fact]
    public void MonthlyBudget_IsTheDefault_AndNeedsNoEndDate()
    {
        BudgetForm? created = null;
        var cut = Render<Budgets>(p => p
            .Add(x => x.OnCreate, form => { created = form; return Task.FromResult(true); }));

        cut.Find("button[title='New budget']").Click();
        cut.Find("#budget-amount").Change("100000");
        cut.Find("form").Submit();

        created!.Period.Should().Be("monthly");
        created.EndDate.Should().BeNull();
    }
}

public class TagSelectorTests : BunitContext
{
    [Fact]
    public void EditingATag_SendsTheNewNameAndColour()
    {
        TagEdit? edit = null;
        var tag = new TagDto(3, "отпуск", "#36A2EB", DateTime.UtcNow);

        var cut = Render<TagSelector>(p => p
            .Add(x => x.Tags, new List<TagDto> { tag })
            .Add(x => x.OnUpdateTag, e => { edit = e; return Task.FromResult(true); }));

        cut.Find("button[title='Edit tag']").Click();
        cut.Find("#tag-name").Change("Отпуск 2026");
        cut.Find(".color-swatch").Click();
        cut.Find(".tag-selector__form .btn--primary").Click();

        edit.Should().NotBeNull();
        edit!.Id.Should().Be(3);
        edit.Form.Name.Should().Be("Отпуск 2026");
        edit.Form.Color.Should().Be(TagColors.Next("#36A2EB"));
        cut.FindAll(".tag-selector__form").Should().BeEmpty("the form closes after saving");
    }
}

public class WalletsTests : BunitContext
{
    [Theory]
    [InlineData(1, "1 участник")]
    [InlineData(3, "3 участника")]
    [InlineData(5, "5 участников")]
    [InlineData(11, "11 участников")]
    [InlineData(21, "21 участник")]
    public void Members_UsesRussianPlurals(int count, string expected)
    {
        UiText.Ru.Members(count).Should().Be(expected);
    }

    [Theory]
    [InlineData(1, "1 member")]
    [InlineData(2, "2 members")]
    public void Members_UsesEnglishPlurals(int count, string expected)
    {
        UiText.En.Members(count).Should().Be(expected);
    }

    [Fact]
    public void OpeningAWallet_ShowsMembersSpendingAndOwnerInvite()
    {
        var wallet = new WalletDto(4, "Семья", "Owner", 2, "ABCD2345", DateTime.UtcNow);
        var view = new WalletView(
            new WalletDetailsDto(4, "Семья", "Owner", "ABCD2345", DateTime.UtcNow,
            [
                new(1, "Анна", "Owner", DateTime.UtcNow, true),
                new(2, "Борис", "Member", DateTime.UtcNow, false)
            ]),
            new WalletSummaryDto("AMD", "month", 0, 40_000, -40_000,
                [new(1, "Анна", 0, 30_000, 1), new(2, "Борис", 0, 10_000, 1)], [], false),
            []);

        var cut = Render<Wallets>(p => p
            .Add(x => x.Items, new List<WalletDto> { wallet })
            .Add(x => x.BotUsername, "@my_expenses_bot")
            .Add(x => x.LoadView, _ => Task.FromResult<WalletView?>(view)));

        cut.Find(".list-row button").Click();

        cut.Markup.Should().Contain("Борис").And.Contain("Анна (you)");
        cut.Find(".wallet-code").TextContent.Should().Be("ABCD2345");
        cut.Markup.Should().Contain("https://t.me/my_expenses_bot?start=join_ABCD2345");
        cut.FindAll("button[title='Remove']").Should().ContainSingle("the owner can remove others but not themselves");
    }

    [Fact]
    public void Members_SeeLeaveInsteadOfDelete()
    {
        var wallet = new WalletDto(4, "Семья", "Member", 2, null, DateTime.UtcNow);
        var view = new WalletView(
            new WalletDetailsDto(4, "Семья", "Member", null, DateTime.UtcNow, [new(2, "Борис", "Member", DateTime.UtcNow, true)]),
            new WalletSummaryDto("AMD", "month", 0, 0, 0, [], [], false),
            []);

        var cut = Render<Wallets>(p => p
            .Add(x => x.Items, new List<WalletDto> { wallet })
            .Add(x => x.LoadView, _ => Task.FromResult<WalletView?>(view)));

        cut.Find(".list-row button").Click();

        cut.Markup.Should().Contain("Leave wallet").And.NotContain("Delete wallet");
        cut.FindAll(".wallet-code").Should().BeEmpty();
    }
}

public class HelpModalTests : BunitContext
{
    [Fact]
    public void ExplainsBotNotifications_AndCloses()
    {
        var closed = false;
        var cut = Render<HelpModal>(p => p.Add(x => x.OnClose, () => closed = true));

        cut.Markup.Should().Contain("Bot notifications");
        cut.Find(".modal-card__actions button").Click();

        closed.Should().BeTrue();
    }

    [Fact]
    public void InRussian_ShowsTheRussianGuide()
    {
        var cut = Render<HelpModal>(p => p.AddCascadingValue(UiText.Ru));

        cut.Markup.Should().Contain("Уведомления от бота").And.Contain("/language");
        cut.Find(".modal-card__actions button").TextContent.Should().Be("Понятно");
    }
}

public class LanguageTests : BunitContext
{
    [Theory]
    [InlineData("ru", "ru")]
    [InlineData("ru-RU", "ru")]
    [InlineData("en-GB", "en")]
    [InlineData("uk", "en")]
    [InlineData(null, "en")]
    public void TelegramLanguage_MapsToASupportedOne(string? code, string expected)
    {
        UiText.LanguageFromTelegram(code).Should().Be(expected);
    }

    [Fact]
    public void LanguageState_StartsInEnglish_AndNotifiesOnChange()
    {
        var state = new LanguageState();
        var changes = 0;
        state.Changed += () => changes++;

        state.Text.Should().BeSameAs(UiText.En);
        state.Set("ru");
        state.Set("ru");

        state.Text.Should().BeSameAs(UiText.Ru);
        changes.Should().Be(1, "setting the current language again is not a change");
        Money.Format(1_234_567_50).Should().Be("1\u00A0234\u00A0567,50", "amounts follow the language");

        state.Set("en");
        Money.Format(1_234_567_50).Should().Be("1,234,567.50");
    }

    [Fact]
    public void Profile_LanguageButtons_PickTheOtherLanguage()
    {
        Services.AddScoped<TelegramService>();
        string? picked = null;
        var cut = Render<ProfileModal>(p => p
            .AddCascadingValue(UiText.Ru)
            .Add(x => x.OnLanguageChanged, (string language) => picked = language));

        cut.Find(".segmented button.active").TextContent.Should().Be("Русский");
        cut.FindAll(".segmented button")[1].Click();
        picked.Should().BeNull("the current language is already selected");

        cut.FindAll(".segmented button")[0].Click();
        picked.Should().Be("en");
    }
}

public class CapitalTests : BunitContext
{
    private static CapitalDto Sample() => new("AMD", 300_000_00, 40_000_000_00, 30_000_000_00, 10_300_000_00, 250_000_00,
        [new AssetDto(1, "Flat", "realestate", "AMD", 40_000_000_00, 40_000_000_00, new DateOnly(2026, 11, 1), 2_000_000_00, false, null)],
        [new LiabilityDto(2, "Mortgage", "mortgage", "AMD", 32_000_000_00, 10m, 240, new DateOnly(2025, 1, 5), 250_000_00,
            30_000_000_00, 30_000_000_00, new DateOnly(2026, 11, 28), 6.25, new DateOnly(2026, 12, 5), 220, new DateOnly(2045, 3, 5), 7, null, false, null)],
        [new NetWorthPointDto(new DateOnly(2026, 10, 1), 0, 0, 0, 10_000_000_00), new NetWorthPointDto(new DateOnly(2026, 11, 1), 0, 0, 0, 10_300_000_00)],
        false);

    [Fact]
    public void ShowsTheNetWorth_ItsParts_AndTheDebtsPace()
    {
        var cut = Render<Capital>(p => p.Add(x => x.Data, Sample()));

        cut.Find(".capital__total strong").TextContent.Should().Contain("10,300,000.00");
        cut.Markup.Should().Contain("Flat").And.Contain("+2,000,000.00");
        cut.Markup.Should().Contain("Mortgage").And.Contain("220 payments left").And.Contain("next 5 Dec 2026");
        cut.Find(".trend-chart polyline").GetAttribute("points").Should().NotBeEmpty();
    }

    [Fact]
    public void EarlyRepayment_SendsTheAmountAndTheChoice()
    {
        LiabilityRepayment? sent = null;
        var cut = Render<Capital>(p => p
            .Add(x => x.Data, Sample())
            .Add(x => x.OnRepay, r => { sent = r; return Task.FromResult(true); }));

        cut.FindAll(".capital__debt-actions button")[0].Click();
        cut.Find("#repay-amount").Change("1000000");
        cut.FindAll(".account-reconcile .segmented button")[1].Click();
        cut.Find(".account-reconcile").Submit();

        sent.Should().Be(new LiabilityRepayment(2, 1_000_000_00, "payment", null));
    }

    [Fact]
    public void AHolding_ShowsUnitsGainAndDividend_AndSellsWithAMinus()
    {
        var shares = new AssetDto(3, "Сбербанк (SBER)", "investment", "RUB", 31_050_00, 31_050_00, new DateOnly(2026, 11, 28), null, false, null,
            new HoldingDto("SBER", 100, 25_000_00, 6_050_00, 310.5m, new DateOnly(2026, 11, 28), "shares", new DateOnly(2026, 12, 10), 36.5m, 3_650_00));
        HoldingTrade? sent = null;
        var cut = Render<Capital>(p => p
            .Add(x => x.Data, Sample() with { Assets = [shares] })
            .Add(x => x.OnTrade, t => { sent = t; return Task.FromResult<TradeResultDto?>(new TradeResultDto(shares, 500_00)); }));

        cut.Markup.Should().Contain("SBER · 100 × 310.5 RUB").And.Contain("+6,050.00 (+24.2%)").And.Contain("Dividends on 10 Dec 2026: ≈ 3,650.00 RUB");

        cut.Find(".row-actions").Click();
        cut.Find("button[title='Buy or sell']").Click();
        cut.FindAll(".account-reconcile .segmented button")[1].Click();
        cut.Find("#trade-units").Change("10");
        cut.Find("#trade-amount").Change("3500");
        cut.Find(".account-reconcile").Submit();

        sent.Should().Be(new HoldingTrade(3, -10, 3_500_00, null));
        cut.Markup.Should().Contain("Sale result: +500.00 RUB");
    }
}

public class WalletSplitPanelTests : BunitContext
{
    [Fact]
    public void ShowsWhoOwesWhom_AndRecordsAPayback()
    {
        var split = new WalletSplitDto(true, new DateOnly(2026, 11, 1), "AMD", 14_000_00,
            [new(1, "Vasya", true, 1, 10_000_00, 7_000_00, 0, 3_000_00), new(2, "Arina", false, 1, 4_000_00, 7_000_00, 0, -3_000_00)],
            [new(2, "Arina", 1, "Vasya", 3_000_00)], [], false);
        WalletSettlementInput? sent = null;
        var cut = Render<WalletSplitPanel>(p => p
            .Add(x => x.WalletId, 5)
            .Add(x => x.Load, _ => Task.FromResult<WalletSplitDto?>(split))
            .Add(x => x.OnSettle, input => { sent = input; return Task.FromResult<WalletSplitDto?>(split with { ToSettle = [] }); }));

        cut.Markup.Should().Contain("Arina → Vasya: 3,000.00 AMD").And.Contain("+3,000.00 AMD");
        cut.Find(".split-payment button").Click();

        sent.Should().Be(new WalletSettlementInput(5, 2, 1, 3_000_00, "AMD"));
        cut.Markup.Should().Contain("All square");
    }
}

public class OnboardingCardTests : BunitContext
{
    [Fact]
    public void ShowsWhatsLeft_AndGoesThere()
    {
        string? went = null;
        var data = new OnboardingDto([new("entry", true), new("accounts", false), new("plan", false), new("capture", false), new("capital", false)], false);
        var cut = Render<OnboardingCard>(p => p.Add(x => x.Data, data).Add(x => x.OnStep, step => went = step));

        cut.Markup.Should().Contain("1 of 5").And.Contain("Say where your money is");
        cut.FindAll(".onboarding__step button")[0].Click();
        went.Should().Be("accounts");
    }

    [Fact]
    public void HiddenOrDone_ShowsNothing()
    {
        Render<OnboardingCard>(p => p.Add(x => x.Data, new OnboardingDto([new("entry", false)], true))).Markup.Trim().Should().BeEmpty();
        Render<OnboardingCard>(p => p.Add(x => x.Data, new OnboardingDto([new("entry", true)], false))).Markup.Trim().Should().BeEmpty();
    }
}

public class ReconcileModalTests : BunitContext
{
    [Fact]
    public void SendsOnlyWhatChanged_AndNewMoney()
    {
        var data = new ReconciliationDto(
            [new ReconcileAccountDto(1, "Card", "card", "AMD", 25_000_00), new ReconcileAccountDto(2, "Rubles", "card", "RUB", 30_000_00)],
            [],
            [],
            [new ReconcileReserveDto(5, "Insurance", "AMD", 30_000_00, 0, 12, new DateOnly(2027, 3, 1))],
            [],
            [],
            null);
        object? sent = null;

        var cut = Render<ReconcileModal>(p => p
            .Add(x => x.Load, _ => Task.FromResult<ReconciliationDto?>(data))
            .Add(x => x.OnSave, request => { sent = request; return Task.FromResult<string?>(null); }));

        cut.Find("button[type='submit']").TextContent.Should().Contain("mark as checked");

        cut.Find("#rc-account-1").Change("30000");
        cut.Find("#rc-reserve-5").Change("29000");
        cut.FindAll("button").First(b => b.TextContent.Contains("Money not in any account")).Click();
        cut.Find(".reconcile__row--new input").Change("Cash");

        cut.Find("button[type='submit']").TextContent.Should().Contain("Save 3 changes");
        cut.Find("form").Submit();

        var json = System.Text.Json.JsonSerializer.Serialize(sent);
        json.Should().Contain("\"Accounts\":[{\"Id\":1,\"BalanceMinor\":3000000}]");
        json.Should().Contain("\"Reserves\":[{\"Id\":5,\"AmountMinor\":2900000,\"SavedMinor\":0}]");
        json.Should().Contain("\"Name\":\"Cash\"");
    }
}

public class ReportsTests : BunitContext
{
    [Fact]
    public void ShowsAverages_TheMonths_AndTheForecast()
    {
        var data = new ReportsDto("AMD",
            [new MonthFlowDto(new DateOnly(2026, 10, 1), 400_000_00, 300_000_00, 100_000_00, 25), new MonthFlowDto(new DateOnly(2026, 11, 1), 0, 50_000_00, -50_000_00, null)],
            400_000_00, 300_000_00, 25,
            [new CategoryShareDto(1, "Food", "🍔", 300_000_00, 100)],
            [],
            new CapitalStructureDto([new StructurePartDto("card", 1_000_000_00, 100)], []),
            [new BudgetVsActualDto(3, "Food", "🍔", 200_000_00, 250_000_00, 125, "monthly")],
            [new ForecastMonthDto(new DateOnly(2026, 12, 1), 400_000_00, 350_000_00, 0, 1_050_000_00, 1_050_000_00)],
            3.3, false);
        int? picked = null;

        var cut = Render<Reports>(p => p.Add(x => x.Data, data).Add(x => x.OnMonthsChanged, m => picked = m));

        cut.Markup.Should().Contain("25%").And.Contain("3.3 months").And.Contain("Food").And.Contain("125%")
            .And.Contain("1,050,000.00").And.Contain("Dec 2026");
        cut.FindAll(".reports__period button")[2].Click();
        picked.Should().Be(24);
    }
}

public class AccessTokensTests : BunitContext
{
    [Fact]
    public void ANewToken_IsShownOnce_WithAReadyConfig()
    {
        string? requested = null;
        var cut = Render<AccessTokens>(p => p
            .Add(x => x.McpUrl, "https://api.example.org/mcp")
            .Add(x => x.Items, new List<ApiTokenDto> { new(1, "Laptop", "eb_abc1234", DateTime.UtcNow, null) })
            .Add(x => x.OnCreate, name =>
            {
                requested = name;
                return Task.FromResult<CreatedApiTokenDto?>(new(new(2, name, "eb_xyz9876", DateTime.UtcNow, null), "eb_xyz9876secret"));
            }));

        cut.Markup.Should().Contain("Laptop").And.Contain("not used yet");
        cut.Find("button.tokens__create").Click();
        cut.Find("#token-name").Input("Claude Desktop");
        cut.Find("form").Submit();

        requested.Should().Be("Claude Desktop");
        cut.Find("#mcp-token").GetAttribute("value").Should().Be("eb_xyz9876secret");
        cut.Find(".tokens__config").TextContent.Should().Contain("https://api.example.org/mcp").And.Contain("Bearer eb_xyz9876secret");

        cut.Find("button.tokens__done").Click();
        cut.FindAll("#mcp-token").Should().BeEmpty();
        cut.FindAll("button.tokens__create").Should().ContainSingle();
    }

    [Fact]
    public void RevokingTheTokenOnScreen_HidesIt()
    {
        JSInterop.Setup<bool>("telegramApp.confirm", _ => true).SetResult(true);
        var items = new List<ApiTokenDto> { new(1, "Laptop", "eb_abc1234", DateTime.UtcNow, null) };
        long? revoked = null;
        var cut = Render<AccessTokens>(p => p
            .Add(x => x.McpUrl, "https://api.example.org/mcp")
            .Add(x => x.Items, items)
            .Add(x => x.OnCreate, name =>
            {
                var info = new ApiTokenDto(2, name, "eb_xyz9876", DateTime.UtcNow, null);
                items.Add(info);
                return Task.FromResult<CreatedApiTokenDto?>(new(info, "eb_xyz9876secret"));
            })
            .Add(x => x.OnRevoke, (long id) => { revoked = id; items.RemoveAll(t => t.Id == id); }));

        cut.Find("button.tokens__create").Click();
        cut.Find("#token-name").Input("Claude Desktop");
        cut.Find("form").Submit();
        cut.FindAll("#mcp-token").Should().ContainSingle();

        cut.FindAll(".wallet-member button[title='Revoke']")[1].Click();

        revoked.Should().Be(2);
        cut.FindAll("#mcp-token").Should().BeEmpty("a revoked token no longer works and must not be offered for copying");
        cut.FindAll(".tokens__fresh").Should().BeEmpty();
    }
}

public class ImportModalTests : BunitContext
{
    [Fact]
    public void PreviewShowsNewAndDuplicates_ThenImportsTheNewOnes()
    {
        JSInterop.Setup<string?>("expensesUtils.readFileContent", _ => true).SetResult("Date;Amount\n28.11.2026;-1500");
        JSInterop.Setup<bool>("telegramApp.confirm", _ => true).SetResult(true);
        var sent = new List<StatementImportForm>();
        var preview = new StatementImportDto(2, 1, 1, 0, 0,
        [
            new StatementPreviewRowDto(2, new DateTime(2026, 11, 28), 150000, "RUB", TransactionType.Expense, "Пятёрочка", null, null, "duplicate", null, 7),
            new StatementPreviewRowDto(3, new DateTime(2026, 11, 28), 70000, "RUB", TransactionType.Expense, "Такси", null, null, "new", null, null)
        ]);

        var cut = Render<ImportModal>(p => p.Add(x => x.Send, form =>
        {
            sent.Add(form);
            return Task.FromResult(form.Commit ? preview with { Created = 1 } : preview);
        }));

        cut.Find("input.file-input").Change("");
        cut.FindAll("button").First(b => b.TextContent.Contains("Check the file")).Click();

        cut.Markup.Should().Contain("Пятёрочка").And.Contain("already recorded");
        cut.FindAll("button").First(b => b.TextContent.Contains("Import 1")).Click();

        sent.Should().HaveCount(2);
        sent[1].Commit.Should().BeTrue();
        sent[1].SkipDuplicates.Should().BeTrue();
        cut.Markup.Should().Contain("Transactions added");
    }
}
