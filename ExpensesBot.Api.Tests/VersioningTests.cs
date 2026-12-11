using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace ExpensesBot.Api.Tests;

public class VersioningTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    [Theory]
    [InlineData("/api/v1/categories")]
    [InlineData("/api/v1.0/categories")]
    public async Task V1InThePath_IsServed_AndReportsSupportedVersions(string path)
    {
        var client = factory.CreateClientForDevUser(400_001);

        var response = await client.GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.GetValues("api-supported-versions").Should().ContainSingle().Which.Should().Be("1.0");
    }

    [Fact]
    public async Task UnknownVersion_IsRejected()
    {
        var client = factory.CreateClientForDevUser(400_002);

        var response = await client.GetAsync("/api/v2/categories");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnversionedPath_IsNotAnEndpoint()
    {
        var client = factory.CreateClientForDevUser(400_003);

        (await client.GetAsync("/api/categories")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Created_PointsToTheVersionedResource()
    {
        var client = factory.CreateClientForDevUser(400_004);

        var response = await client.PostAsync("/api/v1/tags",
            JsonContent.Create(new { Name = "trip", Color = "#36A2EB" }));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location!.OriginalString.Should().StartWith("/api/v1/tags/");
    }

    [Fact]
    public async Task OpenApiDocument_DescribesV1AndAuthentication()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        root.GetProperty("paths").TryGetProperty("/api/v1/transactions", out _).Should().BeTrue();
        var schemes = root.GetProperty("components").GetProperty("securitySchemes");
        schemes.TryGetProperty("TelegramInitData", out _).Should().BeTrue();
        schemes.TryGetProperty("DevUser", out _).Should().BeTrue();
    }

    [Fact]
    public async Task ScalarUi_IsServedAtDocs_AndTheOldAddressRedirects()
    {
        var response = await factory.CreateClient().GetAsync("/docs/");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("ExpensesBot API");

        var old = await factory.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/scalar");
        old.Headers.Location!.OriginalString.Should().Be("/docs");
    }

    [Fact]
    public async Task OpenApiDocument_ShowsExamplesAndTheAnswersEveryRouteMayGive()
    {
        using var document = JsonDocument.Parse(await factory.CreateClient().GetStringAsync("/openapi/v1.json"));
        var create = document.RootElement.GetProperty("paths").GetProperty("/api/v1/transactions").GetProperty("post");

        create.GetProperty("requestBody").GetProperty("content").GetProperty("application/json")
            .GetProperty("example").GetProperty("amountMinor").GetInt64().Should().Be(150000);
        var responses = create.GetProperty("responses");
        responses.TryGetProperty("201", out _).Should().BeTrue();
        responses.TryGetProperty("422", out _).Should().BeTrue();
        responses.GetProperty("429").GetProperty("headers").TryGetProperty("Retry-After", out _).Should().BeTrue();
    }
}

/// <summary>The documentation is public in production too, offering the read-only demo to try requests with.</summary>
public class ProductionDocumentationTests(ProductionDocumentationTests.DemoProductionFactory factory)
    : IClassFixture<ProductionDocumentationTests.DemoProductionFactory>
{
    public sealed class DemoProductionFactory : ProductionWebApplicationFactory
    {
        protected override IDictionary<string, string?> Settings => new Dictionary<string, string?> { ["Demo:Enabled"] = "true" };
    }

    [Fact]
    public async Task Documentation_IsPublished_WithTheDemoScheme_AndWithoutTheDevelopmentShortcut()
    {
        (await factory.CreateClient().GetAsync("/docs/")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var document = JsonDocument.Parse(await factory.CreateClient().GetStringAsync("/openapi/v1.json"));
        var schemes = document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        schemes.TryGetProperty("Demo", out _).Should().BeTrue();
        schemes.TryGetProperty("DevUser", out _).Should().BeFalse();
    }
}
