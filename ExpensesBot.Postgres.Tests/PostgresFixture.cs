using ExpensesBot.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace ExpensesBot.Postgres.Tests;

/// <summary>
/// One PostgreSQL container for the whole run. When Docker isn't there (a laptop without it),
/// <see cref="Unavailable"/> says why and the PostgreSQL tests skip themselves.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string? Unavailable { get; private set; }

    public string ConnectionString => _container!.GetConnectionString();

    public async Task InitializeAsync()
    {
        // The entities keep UTC in plain DateTime columns, as SQLite does: timestamp without time zone.
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

        try
        {
            _container = new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build();
            await _container.StartAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unavailable = $"PostgreSQL in Docker isn't available: {ex.Message}";
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}
