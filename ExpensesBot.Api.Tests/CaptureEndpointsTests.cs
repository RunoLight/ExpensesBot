using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace ExpensesBot.Api.Tests.Endpoints;

/// <summary>Bank messages from phone automations and statement imports, through HTTP.</summary>
public class CaptureEndpointsTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private HttpClient Client(long userId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-User-Id", userId.ToString());
        return client;
    }

    [Fact]
    public async Task AnApplePayPayment_FindsTheCardByName_AndTheFirstStepsTickThemselves()
    {
        var client = Client(990000333);
        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/profile/onboarding");
        before.GetProperty("steps").EnumerateArray().Should().OnlyContain(s => !s.GetProperty("done").GetBoolean());

        var account = await (await client.PostAsJsonAsync("/api/v1/accounts",
            new { Name = "Tinkoff Black", Kind = "card", Currency = "RUB", OpeningBalanceMinor = 10_000_00 }))
            .Content.ReadFromJsonAsync<JsonElement>();

        var paid = await (await client.PostAsJsonAsync("/api/v1/capture/payment",
            new { Amount = "1 234,50 ₽", Merchant = "Самокат", Card = "Tinkoff Black" })).Content.ReadFromJsonAsync<JsonElement>();
        paid.GetProperty("status").GetString().Should().Be("created");
        var entry = paid.GetProperty("transaction");
        entry.GetProperty("amountMinor").GetInt64().Should().Be(1_234_50);
        entry.GetProperty("currency").GetString().Should().Be("RUB");
        entry.GetProperty("note").GetString().Should().Be("Самокат");
        entry.GetProperty("accountId").GetInt64().Should().Be(account.GetProperty("id").GetInt64());

        (await (await client.PostAsJsonAsync("/api/v1/capture/payment", new { Amount = "free" })).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("status").GetString().Should().Be("not_understood");

        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/profile/onboarding");
        after.GetProperty("steps").EnumerateArray().Where(s => s.GetProperty("done").GetBoolean())
            .Select(s => s.GetProperty("step").GetString()).Should().BeEquivalentTo(["entry", "accounts", "capture"]);

        var hidden = await (await client.PutAsJsonAsync("/api/v1/profile/onboarding", new { Hidden = true })).Content.ReadFromJsonAsync<JsonElement>();
        hidden.GetProperty("hidden").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task ABankMessage_IsRecordedOnce_ToTheCardsAccount_WithTheRememberedCategory()
    {
        var client = Client(990000111);
        var account = await (await client.PostAsJsonAsync("/api/v1/accounts",
            new { Name = "Ameria", Kind = "card", Currency = "AMD", OpeningBalanceMinor = 50_000_00, CardSuffix = "1234" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var categories = await client.GetFromJsonAsync<JsonElement>("/api/v1/categories");
        var food = categories.EnumerateArray().First().GetProperty("id").GetInt64();
        await client.PostAsJsonAsync("/api/v1/transactions", new
        {
            AmountMinor = 1_000_00, Currency = "AMD", CategoryId = food, Note = "SAS SUPERMARKET",
            OccurredAtUtc = DateTime.UtcNow.AddDays(-10), Type = 0
        });

        const string sms = "PURCHASE 5,000.00 AMD, CARD ****1234, SAS SUPERMARKET, BALANCE 40,000.00 AMD";
        var first = await (await client.PostAsJsonAsync("/api/v1/capture/bank-message", new { Text = sms, ReconcileBalance = true }))
            .Content.ReadFromJsonAsync<JsonElement>();

        first.GetProperty("status").GetString().Should().Be("created");
        first.GetProperty("transaction").GetProperty("accountId").GetInt64().Should().Be(account.GetProperty("id").GetInt64());
        first.GetProperty("transaction").GetProperty("categoryId").GetInt64().Should().Be(food);
        first.GetProperty("reconciled").GetBoolean().Should().BeTrue();

        var accounts = await client.GetFromJsonAsync<JsonElement>("/api/v1/accounts");
        accounts.GetProperty("accounts")[0].GetProperty("balanceMinor").GetInt64().Should().Be(40_000_00);

        var again = await (await client.PostAsJsonAsync("/api/v1/capture/bank-message", new { Text = sms }))
            .Content.ReadFromJsonAsync<JsonElement>();
        again.GetProperty("status").GetString().Should().Be("duplicate");

        var chat = await (await client.PostAsJsonAsync("/api/v1/capture/bank-message", new { Text = "hello" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        chat.GetProperty("status").GetString().Should().Be("not_understood");
    }

    [Fact]
    public async Task AStatement_IsPreviewed_ThenImportedWithoutTheDuplicates()
    {
        var client = Client(990000222);
        var day = DateTime.UtcNow.Date.AddDays(-3);
        await client.PostAsJsonAsync("/api/v1/transactions", new { AmountMinor = 1_500_00, Currency = "RUB", OccurredAtUtc = day.AddHours(12), Type = 0, Note = "Пятёрочка" });

        var csv = "Дата операции;Статус;Сумма операции;Валюта операции;Описание\n" +
                  $"{day:dd.MM.yyyy} 12:34:00;OK;-1 500,00;RUB;Пятёрочка\n" +
                  $"{day:dd.MM.yyyy} 18:00:00;OK;-700,00;RUB;Яндекс Такси\n" +
                  "nonsense;OK;-1;RUB;x";

        var preview = await (await client.PostAsJsonAsync("/api/v1/import/statement", new { Content = csv }))
            .Content.ReadFromJsonAsync<JsonElement>();
        preview.GetProperty("new").GetInt32().Should().Be(1);
        preview.GetProperty("duplicates").GetInt32().Should().Be(1);
        preview.GetProperty("errors").GetInt32().Should().Be(1);
        preview.GetProperty("created").GetInt32().Should().Be(0);

        var import = await (await client.PostAsJsonAsync("/api/v1/import/statement", new { Content = csv, Commit = true }))
            .Content.ReadFromJsonAsync<JsonElement>();
        import.GetProperty("created").GetInt32().Should().Be(1);

        var again = await (await client.PostAsJsonAsync("/api/v1/import/statement", new { Content = csv }))
            .Content.ReadFromJsonAsync<JsonElement>();
        again.GetProperty("new").GetInt32().Should().Be(0, "both rows are recorded now");

        (await client.PostAsJsonAsync("/api/v1/import/statement", new { Content = "a,b\n1,2" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
