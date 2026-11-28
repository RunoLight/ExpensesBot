using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace ExpensesBot.Api.Tests.Endpoints;

/// <summary>The MCP server at /mcp, driven by the SDK's own client with a personal access token.</summary>
public class McpTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private async Task<string> CreateTokenAsync(long telegramUserId)
    {
        var app = factory.CreateClient();
        app.DefaultRequestHeaders.Add("X-Dev-User-Id", telegramUserId.ToString());
        var response = await app.PostAsJsonAsync("/api/v1/profile/tokens", new { Name = "Claude" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private async Task<McpClient> ConnectAsync(string token)
    {
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            http, null, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private static string TextOf(CallToolResult result) =>
        string.Join("", result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    [Fact]
    public async Task AToken_Lists_AndUsesTheTools()
    {
        var token = await CreateTokenAsync(880000111);
        token.Should().StartWith("eb_");

        await using var client = await ConnectAsync(token);
        var tools = await client.ListToolsAsync();
        tools.Select(t => t.Name).Should().Contain(["get_profile", "add_transaction", "get_capital", "add_debt", "reconcile", "get_reports"]);

        var added = await client.CallToolAsync("add_transaction", new Dictionary<string, object?> { ["amount"] = 1500, ["note"] = "Coffee", ["currency"] = "AMD" });
        added.IsError.Should().NotBe(true, TextOf(added));

        var listed = await client.CallToolAsync("list_transactions", new Dictionary<string, object?> { ["search"] = "coffee" });
        TextOf(listed).Should().Contain("150000");

        var invalid = await client.CallToolAsync("add_transaction", new Dictionary<string, object?> { ["amount"] = -5, ["currency"] = "AMD" });
        invalid.IsError.Should().BeTrue();
        TextOf(invalid).Should().Contain("positive");
    }

    [Fact]
    public async Task UpdatingATransaction_KeepsWhatWasntMentioned()
    {
        var token = await CreateTokenAsync(880000333);
        await using var client = await ConnectAsync(token);

        var added = await client.CallToolAsync("add_transaction", new Dictionary<string, object?> { ["amount"] = 2000, ["note"] = "Lunch", ["currency"] = "AMD" });
        var id = JsonDocument.Parse(TextOf(added)).RootElement.GetProperty("id").GetInt64();

        var updated = await client.CallToolAsync("update_transaction", new Dictionary<string, object?> { ["id"] = id, ["amount"] = 2500 });
        updated.IsError.Should().NotBe(true, TextOf(updated));
        var entry = JsonDocument.Parse(TextOf(updated)).RootElement;
        entry.GetProperty("amountMinor").GetInt64().Should().Be(250000);
        entry.GetProperty("note").GetString().Should().Be("Lunch");
        entry.GetProperty("currency").GetString().Should().Be("AMD");
    }

    [Fact]
    public async Task WithoutAValidToken_ItIsRefused()
    {
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "eb_not-a-real-token");
        var response = await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ATokenCantMakeMoreTokens()
    {
        var token = await CreateTokenAsync(880000222);
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        (await http.PostAsJsonAsync("/api/v1/profile/tokens", new { Name = "More" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.DeleteAsync("/api/v1/profile")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "a token can't delete the account");
        (await http.GetAsync("/api/v1/admin/stats")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync("/api/v1/accounts")).StatusCode.Should().Be(HttpStatusCode.OK, "the rest of the API works with a token");
    }
}
