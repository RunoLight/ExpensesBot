using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace ExpensesBot.Api.Tests.Endpoints;

/// <summary>The public demo: a made-up household anyone may look at, and nobody may change.</summary>
public class DemoTests(DemoTests.DemoFactory factory) : IClassFixture<DemoTests.DemoFactory>
{
    public sealed class DemoFactory : CustomWebApplicationFactory
    {
        protected override IDictionary<string, string?> Settings => new Dictionary<string, string?> { ["Demo:Enabled"] = "true" };
    }

    private HttpClient Visitor(string language)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"demo {language}");
        return client;
    }

    [Fact]
    public async Task Health_SaysTheDemoIsOn()
    {
        var report = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/health");

        report.GetProperty("checks").GetProperty("demo").GetProperty("description").GetString().Should().Be("enabled");
    }

    [Fact]
    public async Task AVisitor_SeesAHousehold_InTheirLanguage()
    {
        var client = Visitor("ru");

        var capital = await client.GetFromJsonAsync<JsonElement>("/api/v1/capital?currency=AMD");
        capital.GetProperty("assets").GetArrayLength().Should().Be(3);
        capital.GetProperty("liabilities")[0].GetProperty("name").GetString().Should().Contain("Ипотека");
        capital.GetProperty("history").GetArrayLength().Should().BeGreaterThan(5);

        var entries = await client.GetFromJsonAsync<JsonElement>("/api/v1/transactions?pageSize=50");
        entries.GetArrayLength().Should().BeGreaterThan(20);

        var reports = await client.GetAsync("/api/v1/reports?months=6");
        reports.StatusCode.Should().Be(HttpStatusCode.OK);

        var english = await Visitor("en").GetFromJsonAsync<JsonElement>("/api/v1/capital?currency=USD");
        english.GetProperty("liabilities")[0].GetProperty("name").GetString().Should().Contain("Mortgage");
    }

    [Fact]
    public async Task NothingCanBeChanged()
    {
        var client = Visitor("ru");
        var response = await client.PostAsJsonAsync("/api/v1/transactions", new { AmountMinor = 100, Currency = "AMD", Type = 0 });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).Should().Contain("демо");
        (await client.DeleteAsync("/api/v1/profile")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
