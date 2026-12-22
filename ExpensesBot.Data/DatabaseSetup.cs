using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ExpensesBot.Data;

public enum DatabaseProvider
{
    /// <summary>One file, nothing to install: the default, and what production runs on.</summary>
    Sqlite,

    /// <summary>A PostgreSQL server.</summary>
    Postgres
}

/// <summary>
/// Which database the API and the Worker open: <c>Database:Provider</c> names the engine and
/// <c>ConnectionStrings:ExpensesDatabase</c> says where it is. Everything above works through
/// <see cref="ExpensesDbContext"/> and doesn't know the answer.
/// </summary>
public static class DatabaseSetup
{
    public const string ProviderKey = "Database:Provider";
    public const string ConnectionStringName = "ExpensesDatabase";

    /// <summary>
    /// SQLite's migrations live next to the model; PostgreSQL has its own set, because a migration
    /// spells out column types. The hosts reference the assembly so that it ships with them.
    /// </summary>
    public const string PostgresMigrationsAssembly = "ExpensesBot.Data.Postgres";

    public static IServiceCollection AddExpensesDatabase(this IServiceCollection services, IConfiguration configuration) =>
        services.AddDbContext<ExpensesDbContext>(options => options.UseExpensesDatabase(
            ReadProvider(configuration), configuration.GetConnectionString(ConnectionStringName)));

    public static DbContextOptionsBuilder UseExpensesDatabase(
        this DbContextOptionsBuilder options, DatabaseProvider provider, string? connectionString) => provider switch
    {
        DatabaseProvider.Postgres => options.UseNpgsql(
            DatabaseConnection.Require(connectionString), npgsql => npgsql.MigrationsAssembly(PostgresMigrationsAssembly)),
        _ => options.UseSqlite(DatabaseConnection.Resolve(connectionString))
    };

    private static DatabaseProvider ReadProvider(IConfiguration configuration)
    {
        var value = configuration[ProviderKey];
        if (string.IsNullOrWhiteSpace(value))
            return DatabaseProvider.Sqlite;

        // Enum.TryParse alone would accept any number.
        return Enum.TryParse<DatabaseProvider>(value, ignoreCase: true, out var provider) && Enum.IsDefined(provider)
            ? provider
            : throw new InvalidOperationException(
                $"{ProviderKey} is '{value}'; it can be {string.Join(" or ", Enum.GetNames<DatabaseProvider>())}.");
    }
}
