using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace ExpensesBot.Api.Tests.Endpoints;

/// <summary>The capital, reconciliation and reports routes, end to end through HTTP and JSON.</summary>
public class CapitalEndpointsTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private HttpClient Client(long userId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-User-Id", userId.ToString());
        return client;
    }

    [Fact]
    public async Task ALoan_AnAsset_AReconciliation_AndTheReports()
    {
        var client = Client(777000111);

        var debt = await client.PostAsJsonAsync("/api/v1/liabilities", new
        {
            Name = "Car loan", Kind = "loan", Currency = "AMD", PrincipalMinor = 1_200_000_00, AnnualRate = 12.5m,
            TermMonths = 24, FirstPaymentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10))
        });
        debt.StatusCode.Should().Be(HttpStatusCode.Created);

        var asset = await client.PostAsJsonAsync("/api/v1/assets", new { Name = "Car", Kind = "vehicle", Currency = "USD", ValueMinor = 15_000_00 });
        asset.StatusCode.Should().Be(HttpStatusCode.Created);
        var assetId = (await asset.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var capital = await client.GetFromJsonAsync<JsonElement>("/api/v1/capital?currency=AMD");
        capital.GetProperty("liabilitiesMinor").GetInt64().Should().Be(1_200_000_00);
        capital.GetProperty("liabilities")[0].GetProperty("paymentsLeft").GetInt32().Should().Be(24);

        var recurring = await client.GetFromJsonAsync<JsonElement>("/api/v1/recurring");
        recurring.EnumerateArray().Should().ContainSingle(r => r.GetProperty("liabilityId").ValueKind == JsonValueKind.Number);

        var reconcile = await client.PostAsJsonAsync("/api/v1/reconciliation", new
        {
            Assets = new[] { new { Id = assetId, ValueMinor = 14_000_00 } },
            NewAccounts = new[] { new { Name = "Cash", Kind = "cash", Currency = "AMD", BalanceMinor = 30_000_00 } }
        });
        reconcile.StatusCode.Should().Be(HttpStatusCode.OK);
        (await reconcile.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("changed").GetInt32().Should().Be(2);

        var reports = await client.GetAsync("/api/v1/reports?months=6");
        reports.StatusCode.Should().Be(HttpStatusCode.OK);
        (await reports.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("forecast").GetArrayLength().Should().Be(12);
    }

    [Fact]
    public async Task DeletingADebtPayment_GivesItBack()
    {
        var client = Client(777000333);
        var debt = await client.PostAsJsonAsync("/api/v1/liabilities", new
        {
            Name = "Phone", Kind = "loan", Currency = "AMD", PrincipalMinor = 120_000_00, AnnualRate = 0m,
            TermMonths = 12, FirstPaymentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10))
        });
        var debtId = (await debt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var rule = (await client.GetFromJsonAsync<JsonElement>("/api/v1/recurring")).EnumerateArray()
            .Single(r => r.GetProperty("liabilityId").ValueKind == JsonValueKind.Number && r.GetProperty("liabilityId").GetInt64() == debtId);
        var nextBefore = rule.GetProperty("nextRunDate").GetString();

        var paid = await client.PostAsync($"/api/v1/recurring/{rule.GetProperty("id").GetInt64()}/execute", null);
        paid.StatusCode.Should().Be(HttpStatusCode.OK);
        var entryId = (await paid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await BalanceAsync()).Should().Be(110_000_00);

        (await client.DeleteAsync($"/api/v1/transactions/{entryId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await BalanceAsync()).Should().Be(120_000_00, "the deleted payment didn't pay anything");
        var after = (await client.GetFromJsonAsync<JsonElement>("/api/v1/recurring")).EnumerateArray()
            .Single(r => r.GetProperty("id").GetInt64() == rule.GetProperty("id").GetInt64());
        after.GetProperty("nextRunDate").GetString().Should().Be(nextBefore, "the early payment is taken back");

        async Task<long> BalanceAsync() =>
            (await client.GetFromJsonAsync<JsonElement>("/api/v1/capital?currency=AMD")).GetProperty("liabilities").EnumerateArray()
            .Single(l => l.GetProperty("id").GetInt64() == debtId).GetProperty("balanceMinor").GetInt64();
    }

    [Fact]
    public async Task AnotherUsersWallet_IsNotFound() =>
        (await Client(777000222).GetAsync("/api/v1/reports?walletId=999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
}
