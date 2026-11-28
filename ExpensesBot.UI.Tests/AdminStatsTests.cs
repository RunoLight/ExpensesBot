using System.Net;
using System.Text;
using Bunit;
using ExpensesBot.UI.Components;
using ExpensesBot.UI.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.UI.Tests.Components;

public class AdminStatsTests : BunitContext
{
    private const string Report = """
        {
          "generatedAtUtc": "2026-11-09T10:15:00Z",
          "totalUsers": 42, "newUsers7": 5, "newUsers30": 12,
          "activeToday": 7, "active7": 15, "active30": 30,
          "appUsers30": 22, "botUsers30": 18,
          "entriesTotal": 1200, "entries30": 310,
          "entriesBySource30": { "app": 200, "bot": 90, "recurring": 20 },
          "days": [
            { "date": "2026-11-08", "activeUsers": 6, "appUsers": 4, "botUsers": 3, "newUsers": 1, "entries": 12 },
            { "date": "2026-11-09", "activeUsers": 7, "appUsers": 5, "botUsers": 3, "newUsers": 0, "entries": 0 }
          ],
          "cohorts": [
            { "weekStart": "2026-10-26", "users": 4, "retention": [0.5, 0.25] },
            { "weekStart": "2026-11-02", "users": 3, "retention": [0.333] }
          ],
          "featureUsers": { "wallets": 6, "budgets": 9 },
          "wallets": 10, "sharedWallets": 6, "activeFamilies7": 4,
          "languages": { "ru": 30, "en": 12 },
          "displayCurrencies": { "RUB": 25, "USD": 17 },
          "feedback30": 3
        }
        """;

    private void UseApi(HttpStatusCode status, string body = "")
    {
        var http = new HttpClient(new StubHandler(status, body)) { BaseAddress = new Uri("https://api.test/") };
        Services.AddSingleton(new ExpensesApiClient(http));
    }

    [Fact]
    public void ShowsHowManyPeopleUseTheApp_AndHowTheyComeBack()
    {
        UseApi(HttpStatusCode.OK, Report);

        var cut = Render<AdminStats>();

        cut.WaitForAssertion(() => cut.FindAll(".stat-tile").Should().HaveCount(5));
        cut.Find(".stat-tile__value").TextContent.Should().Be("42");
        cut.Markup.Should().Contain("50% of monthly users come back within a week");

        // Two days of bars in each daily chart, the empty day drawn as a baseline stub.
        cut.FindAll(".daily-bars").Should().HaveCount(2);
        cut.FindAll(".daily-bars__fill").Should().HaveCount(3);
        cut.Find(".daily-bars__hit title").TextContent.Should().Be("8 Nov: 6");

        var rows = cut.FindAll(".cohort-table tbody tr");
        rows.Should().HaveCount(2);
        rows[0].TextContent.Should().Contain("50%").And.Contain("25%");
        rows[1].QuerySelectorAll(".cohort-table__empty").Should().HaveCount(1, "the newest cohort has had one week");

        cut.Markup.Should().Contain("Shared wallets").And.Contain("RUB 25, USD 17");
    }

    [Fact]
    public void WhenTheServerRefuses_OffersToRetry()
    {
        UseApi(HttpStatusCode.NotFound);

        var cut = Render<AdminStats>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Couldn't load the statistics."));
        cut.Find("button").TextContent.Should().Be("Try again");
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
