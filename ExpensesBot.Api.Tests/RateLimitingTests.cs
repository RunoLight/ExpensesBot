using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ExpensesBot.Api.Tests;

/// <summary>A tiny bucket that barely refills, so a handful of requests hits the limit.</summary>
public class RateLimitedWebApplicationFactory : CustomWebApplicationFactory
{
    public const int TokenLimit = 3;

    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["RateLimiting:TokenLimit"] = TokenLimit.ToString(),
        ["RateLimiting:TokensPerMinute"] = "1"
    };

    public ConcurrentQueue<string> Warnings { get; } = new();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Serilog's factory ignores the registered providers, so the whole factory is replaced.
        builder.ConfigureServices(services => services.AddSingleton<ILoggerFactory>(_ =>
            LoggerFactory.Create(logging => logging.AddProvider(new WarningCollector(Warnings)))));
        return base.CreateHost(builder);
    }

    private sealed class WarningCollector(ConcurrentQueue<string> warnings) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                warnings.Enqueue(formatter(state, exception));
        }

        public void Dispose()
        {
        }
    }
}

public class RateLimitingTests(RateLimitedWebApplicationFactory factory) : IClassFixture<RateLimitedWebApplicationFactory>
{
    [Fact]
    public async Task ExceedingTheBucket_Returns429WithRetryAfter()
    {
        var client = factory.CreateClientForDevUser(300_001);

        for (var i = 0; i < RateLimitedWebApplicationFactory.TokenLimit; i++)
            (await client.GetAsync("/api/v1/categories")).StatusCode.Should().Be(HttpStatusCode.OK);

        var limited = await client.GetAsync("/api/v1/categories");

        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();
        var problem = await limited.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(429);
    }

    [Fact]
    public async Task EachUser_HasTheirOwnBucket()
    {
        var greedy = factory.CreateClientForDevUser(300_002);
        for (var i = 0; i <= RateLimitedWebApplicationFactory.TokenLimit; i++)
            await greedy.GetAsync("/api/v1/categories");

        var other = factory.CreateClientForDevUser(300_003);

        (await other.GetAsync("/api/v1/categories")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(300_004, "/api/v1/transactions/987654", "transactions/{")]
    [InlineData(300_005, "/api/v1/nothing%0D%0AFake-log-entry", "(no route)")]
    public async Task TheLog_NamesTheRoute_NotWhatTheCallerTyped(long userId, string path, string route)
    {
        var client = factory.CreateClientForDevUser(userId);

        for (var i = 0; i <= RateLimitedWebApplicationFactory.TokenLimit; i++)
            await client.DeleteAsync(path);

        factory.Warnings.Should().ContainSingle(w => w.StartsWith("Rate limit exceeded") && w.Contains(route))
            .Which.Should().NotContainAny("987654", "Fake", "\n");
    }

    [Fact]
    public async Task HealthProbes_AreNeverLimited()
    {
        var client = factory.CreateClient();

        for (var i = 0; i < RateLimitedWebApplicationFactory.TokenLimit * 3; i++)
            (await client.GetAsync("/alive")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
