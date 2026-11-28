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
    public async Task Shares_ByTicker_TradedAndPaid()
    {
        var client = Client(777000444);

        var lookup = await client.GetAsync("/api/v1/securities/sber");
        lookup.StatusCode.Should().Be(HttpStatusCode.OK, await lookup.Content.ReadAsStringAsync());
        var found = await lookup.Content.ReadFromJsonAsync<JsonElement>();
        found.GetProperty("name").GetString().Should().Be("Сбербанк");
        found.GetProperty("currency").GetString().Should().Be("RUB");
        (await client.GetAsync("/api/v1/securities/NOPE")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var account = await client.PostAsJsonAsync("/api/v1/accounts", new { Name = "Broker", Kind = "other", Currency = "RUB", OpeningBalanceMinor = 100_000_00 });
        var accountId = (await account.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var created = await client.PostAsJsonAsync("/api/v1/assets", new { Kind = "investment", Currency = "AMD", ValueMinor = 0, Ticker = "SBER", Quantity = 10, CostMinor = 2_800_00 });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var asset = await created.Content.ReadFromJsonAsync<JsonElement>();
        var assetId = asset.GetProperty("id").GetInt64();
        asset.GetProperty("currency").GetString().Should().Be("RUB", "the exchange's currency, not the one asked");
        asset.GetProperty("name").GetString().Should().Be("Сбербанк (SBER)");
        asset.GetProperty("valueMinor").GetInt64().Should().Be(3_000_00);
        var holding = asset.GetProperty("security");
        holding.GetProperty("gainMinor").GetInt64().Should().Be(200_00);
        holding.GetProperty("nextPayoutMinor").GetInt64().Should().Be(350_00);

        var bought = await client.PostAsJsonAsync($"/api/v1/assets/{assetId}/trades", new { Quantity = 10, AmountMinor = 3_000_00, AccountId = accountId });
        bought.StatusCode.Should().Be(HttpStatusCode.OK, await bought.Content.ReadAsStringAsync());
        (await bought.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("asset").GetProperty("valueMinor").GetInt64().Should().Be(6_000_00);

        var sold = await client.PostAsJsonAsync($"/api/v1/assets/{assetId}/trades", new { Quantity = -5, AmountMinor = 1_600_00, AccountId = accountId });
        var sale = await sold.Content.ReadFromJsonAsync<JsonElement>();
        sale.GetProperty("realizedGainMinor").GetInt64().Should().Be(1_600_00 - 1_450_00, "5 of 20 units carry a quarter of 5 800");
        (await client.PostAsJsonAsync($"/api/v1/assets/{assetId}/trades", new { Quantity = -100, AmountMinor = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var paid = await client.PostAsJsonAsync($"/api/v1/assets/{assetId}/payouts", new { AmountMinor = 525_00, AccountId = accountId });
        paid.StatusCode.Should().Be(HttpStatusCode.OK);

        var accounts = await client.GetFromJsonAsync<JsonElement>("/api/v1/accounts?currency=RUB");
        accounts.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("id").GetInt64() == accountId)
            .GetProperty("balanceMinor").GetInt64().Should().Be(100_000_00 - 3_000_00 + 1_600_00 + 525_00);

        var entries = await client.GetFromJsonAsync<JsonElement>("/api/v1/transactions?search=SBER");
        entries.EnumerateArray().Should().ContainSingle(t => t.GetProperty("amountMinor").GetInt64() == 525_00);
    }

    [Fact]
    public async Task AnotherUsersWallet_IsNotFound() =>
        (await Client(777000222).GetAsync("/api/v1/reports?walletId=999999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
}
