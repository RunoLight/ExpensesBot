using System.Collections.Concurrent;
using ExpensesBot.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ExpensesBot.Testing;

/// <summary>
/// Databases for tests on one PostgreSQL server. The migrations run once, into a template;
/// a test's database is then a copy of it, which takes milliseconds.
/// </summary>
public sealed class PostgresServer
{
    private static readonly ConcurrentDictionary<string, PostgresServer> Servers = new();

    private readonly string _connectionString;
    private readonly Lazy<string> _template;

    private PostgresServer(string connectionString)
    {
        _connectionString = connectionString;
        _template = new Lazy<string>(CreateTemplate);
    }

    public static PostgresServer At(string connectionString) => Servers.GetOrAdd(connectionString, c => new PostgresServer(c));

    /// <summary>Creates a database and returns the connection string to it.</summary>
    public string CreateDatabase(string name, bool migrated)
    {
        Execute(_connectionString, migrated
            ? $"CREATE DATABASE {name} TEMPLATE {_template.Value}"
            : $"CREATE DATABASE {name}");
        return ConnectionStringTo(name);
    }

    public static void DropDatabase(string connectionString)
    {
        using (var connection = new NpgsqlConnection(connectionString))
            NpgsqlConnection.ClearPool(connection);

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var name = builder.Database;
        builder.Database = "postgres";
        Execute(builder.ToString(), $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
    }

    private string CreateTemplate()
    {
        var name = $"expensesbot_template_{Guid.NewGuid():N}";
        var target = CreateDatabase(name, migrated: false);

        var options = new DbContextOptionsBuilder<ExpensesDbContext>();
        options.UseExpensesDatabase(DatabaseProvider.Postgres, target);
        using (var db = new ExpensesDbContext(options.Options))
            db.Database.Migrate();

        // A database can't be copied while anyone is connected to it.
        using (var connection = new NpgsqlConnection(target))
            NpgsqlConnection.ClearPool(connection);

        AppDomain.CurrentDomain.ProcessExit += (_, _) => DropDatabase(target);
        return name;
    }

    // Every test has a pool of its own; small ones keep the server's connection limit out of reach.
    private string ConnectionStringTo(string database) =>
        new NpgsqlConnectionStringBuilder(_connectionString) { Database = database, MaxPoolSize = 20 }.ToString();

    private static void Execute(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
