using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Localization;
using ExpensesBot.UI.Models;
using ExpensesBot.UI.Sections;
using ExpensesBot.UI.Services;
using ExpensesBot.UI.State;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.UI.Tests;

/// <summary>The whole page over a fake API: what each change sends, what it reloads, where an error is shown.</summary>
public sealed class HomePageTests : BunitContext
{
    private readonly FakeApi _api = new();

    public HomePageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(new ExpensesApiClient(new HttpClient(_api) { BaseAddress = new Uri("http://api/") }));
        Services.AddSingleton<LanguageState>();
        Services.AddScoped<TelegramService>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
    }

    [Theory]
    [InlineData(Tabs.Home, typeof(HomeSection))]
    [InlineData(Tabs.Accounts, typeof(AccountsSection))]
    [InlineData(Tabs.Capital, typeof(CapitalSection))]
    [InlineData(Tabs.Reports, typeof(ReportsSection))]
    [InlineData(Tabs.Planning, typeof(PlanningSection))]
    [InlineData(Tabs.More, typeof(MoreSection))]
    public async Task EveryTab_ShowsItsSection(string tab, Type section)
    {
        var app = Render<App>();

        await SelectAsync(app, tab);

        app.FindComponents<SectionBase>().Should().ContainSingle().Which.Instance.Should().BeOfType(section);
        app.FindComponents<ErrorBanner>().Should().BeEmpty();
    }

    [Fact]
    public void SomeoneTheApiDoesntKnow_IsAskedToSignIn_AndNothingElseIsRequested()
    {
        _api.Fail("GET /api/v1/profile", HttpStatusCode.Unauthorized);

        var app = Render<App>();

        app.Find(".sign-in-needed");
        app.FindAll(".fab").Should().BeEmpty();
        _api.Requests.Should().Equal("GET /api/v1/profile");
    }

    [Fact]
    public async Task ANewEntry_IsSent_TheSheetCloses_AndTheTotalsAreAskedAgain()
    {
        var app = Render<App>();
        app.Find(".fab").Click();
        var form = app.FindComponent<TransactionForm>().Instance;
        form.Form.Amount = 15;
        form.Form.Note = "Coffee";
        _api.Requests.Clear();

        await app.InvokeAsync(() => form.OnSubmit.InvokeAsync());

        _api.Requests[0].Should().Be("POST /api/v1/transactions");
        _api.Requests.Should().Contain(["GET /api/v1/transactions/summary", "GET /api/v1/transactions", "GET /api/v1/budgets", "GET /api/v1/accounts"]);
        _api.Requests.Should().NotContain("GET /api/v1/tags", "an entry changes no tags");
        app.FindComponents<TransactionForm>().Should().BeEmpty();
    }

    [Fact]
    public async Task ARefusedChange_IsExplainedInTheBanner_AndTheFormStays()
    {
        _api.Fail("POST /api/v1/transactions", HttpStatusCode.BadRequest, "No such category");
        var app = Render<App>();
        app.Find(".fab").Click();
        var form = app.FindComponent<TransactionForm>().Instance;
        form.Form.Amount = 15;

        await app.InvokeAsync(() => form.OnSubmit.InvokeAsync());

        app.FindComponents<ErrorBanner>().Should().NotBeEmpty();
        app.FindComponent<ErrorBanner>().Instance.Message.Should().Contain("No such category");
        app.FindComponent<TransactionForm>().Instance.Form.Amount.Should().Be(15);
        app.FindComponent<TransactionForm>().Instance.Saving.Should().BeFalse();
    }

    [Fact]
    public async Task ABudgetThatEndsBeforeItStarts_IsNotSent()
    {
        var app = Render<App>();
        await SelectAsync(app, Tabs.Planning);
        _api.Requests.Clear();

        var saved = await app.InvokeAsync(() => app.FindComponent<Budgets>().Instance.OnCreate(
            new BudgetForm { Amount = 10, Period = "custom", StartDate = new DateTime(2026, 5, 2), EndDate = new DateTime(2026, 5, 1) }));

        saved.Should().BeFalse();
        _api.Requests.Should().BeEmpty();
        app.FindComponent<ErrorBanner>().Instance.Message.Should().Be(UiText.En.EndAfterStart);
    }

    [Fact]
    public async Task AnAnswerForAPeriodAlreadyLeft_IsDropped()
    {
        var app = Render<App>();
        SummaryCard Card() => app.FindComponent<SummaryCard>().Instance;
        var slow = _api.Hold("mode=30days", UserSummaryDto.Empty("AMD") with { TotalExpenseMinor = 111 });
        _api.Answer("mode=all", UserSummaryDto.Empty("AMD") with { TotalExpenseMinor = 222 });

        var first = app.InvokeAsync(() => Card().OnModeChanged.InvokeAsync("30days"));
        Card().Loading.Should().BeTrue();
        await app.InvokeAsync(() => Card().OnModeChanged.InvokeAsync("all"));
        slow.SetResult();
        await first;

        Card().Summary.TotalExpenseMinor.Should().Be(222);
        Card().Loading.Should().BeFalse();
    }

    [Fact]
    public async Task TheDisplayCurrency_ChangesTheTotals_NotTheEntryCurrency()
    {
        var app = Render<App>();
        await app.InvokeAsync(() => app.FindComponent<AppHeader>().Instance.OnProfile.InvokeAsync());

        await app.InvokeAsync(() => app.FindComponent<ProfileModal>().Instance.OnDisplayCurrencyChanged.InvokeAsync("USD"));

        var profile = app.FindComponent<ProfileModal>().Instance;
        (profile.DisplayCurrency, profile.EntryCurrency).Should().Be(("USD", "AMD"));
        _api.Queries.Last(q => q.StartsWith("GET /api/v1/transactions/summary", StringComparison.Ordinal)).Should().Contain("currency=USD");
    }

    private static Task SelectAsync(IRenderedComponent<App> app, string tab) =>
        app.InvokeAsync(() => app.FindComponent<TabBar>().Instance.OnSelected.InvokeAsync(tab));

    /// <summary>An empty account: lists are empty, everything else has its defaults.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private readonly List<(string Part, Func<Task<HttpResponseMessage>> Answer)> _special = [];

        /// <summary>"GET /api/v1/budgets", in order.</summary>
        public List<string> Requests { get; } = [];

        /// <summary>The same with the query string.</summary>
        public List<string> Queries { get; } = [];

        public void Answer(string part, object body) => _special.Add((part, () => Task.FromResult(Json(body))));

        public void Fail(string request, HttpStatusCode status, string title = "") =>
            _special.Add((request, () => Task.FromResult(Json(new { title }, status))));

        /// <summary>Answers only once the returned source is completed.</summary>
        public TaskCompletionSource Hold(string part, object body)
        {
            var release = new TaskCompletionSource();
            _special.Add((part, async () =>
            {
                await release.Task;
                return Json(body);
            }));
            return release;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = $"{request.Method} {request.RequestUri.PathAndQuery}";
            Requests.Add($"{request.Method} {path}");
            Queries.Add(query);

            var special = _special.FirstOrDefault(s => query.Contains(s.Part, StringComparison.Ordinal));
            return special.Answer is not null ? special.Answer() : Task.FromResult(Json(request.Method == HttpMethod.Get ? Default(path) : new { id = 1 }));
        }

        private static object Default(string path) => path switch
        {
            "/api/v1/profile" => new UserProfileDto(1, "Vasya", "AMD", 0, 0, DisplayCurrency: "AMD", EntryCurrency: "AMD"),
            "/api/v1/profile/onboarding" => new OnboardingDto([], Hidden: true),
            "/api/v1/transactions/summary" => UserSummaryDto.Empty("AMD"),
            "/api/v1/accounts" => AccountsDto.Empty("AMD"),
            "/api/v1/capital" => CapitalDto.Empty("AMD"),
            "/api/v1/reserves" => ReservesDto.Empty("AMD"),
            "/api/v1/reports" => new ReportsDto("AMD", [], 0, 0, null, [], [], new CapitalStructureDto([], []), [], [], null, false),
            _ => Array.Empty<object>()
        };

        private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
        };
    }
}
