using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ExpensesBot.Testing;

/// <summary>
/// A test's own database, created from the real migrations and gone after it. It is SQLite in memory,
/// or a database on the PostgreSQL server named by <see cref="PostgresVariable"/>: the same tests
/// then check that every query and every constraint means the same thing there.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    public const string PostgresVariable = "EXPENSES_TEST_POSTGRES";

    private readonly SqliteConnection? _keepAlive;
    private readonly string? _file;

    /// <param name="migrate">False leaves it empty, for the host under test to migrate.</param>
    /// <param name="onDisk">SQLite in a file: connections in memory share locks, which separate processes don't.</param>
    public TestDatabase(bool migrate = true, bool onDisk = false)
    {
        var name = $"expensesbot_test_{Guid.NewGuid():N}";

        if (Environment.GetEnvironmentVariable(PostgresVariable) is { Length: > 0 } server)
        {
            Provider = DatabaseProvider.Postgres;
            ConnectionString = PostgresServer.At(server).CreateDatabase(name, migrate);
            return;
        }

        if (onDisk)
        {
            _file = Path.Combine(Path.GetTempPath(), $"{name}.db");
            ConnectionString = $"Data Source={_file};Pooling=False";
        }
        else
        {
            // A shared-cache in-memory database lives as long as one connection is open.
            ConnectionString = $"Data Source={name};Mode=Memory;Cache=Shared";
            _keepAlive = new SqliteConnection(ConnectionString);
            _keepAlive.Open();
        }

        if (migrate)
        {
            using var db = CreateContext();
            db.Database.Migrate();
        }
    }

    public DatabaseProvider Provider { get; }

    public string ConnectionString { get; }

    /// <summary>The settings a host reads to open this database.</summary>
    public IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        [DatabaseSetup.ProviderKey] = Provider.ToString(),
        [$"ConnectionStrings:{DatabaseSetup.ConnectionStringName}"] = ConnectionString
    };

    public ExpensesDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ExpensesDbContext>();
        options.UseExpensesDatabase(Provider, ConnectionString);
        return new ExpensesDbContext(options.Options);
    }

    public async Task<User> AddUserAsync(long telegramUserId = 1, string? language = null)
    {
        await using var db = CreateContext();
        var user = UserFactory.Create(telegramUserId, $"User {telegramUserId}", language);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task AddAsync(params object[] entities)
    {
        await using var db = CreateContext();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }

    public void Dispose()
    {
        if (Provider == DatabaseProvider.Postgres)
            PostgresServer.DropDatabase(ConnectionString);

        _keepAlive?.Dispose();

        if (_file is not null)
            foreach (var file in new[] { _file, _file + "-wal", _file + "-shm" })
                File.Delete(file);
    }
}
