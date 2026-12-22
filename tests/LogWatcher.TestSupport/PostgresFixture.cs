using LogWatcher.Storage;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace LogWatcher.TestSupport;

/// <summary>
/// One Postgres container shared by every test in a project. Each test creates its own database in it.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    /// <summary>The same image as in compose.yaml.</summary>
    public const string Image = "postgres:18-alpine";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>Creates an empty database.</summary>
    /// <param name="timeZone">Time zone of its connections, to prove that results don't depend on it.</param>
    public async Task<NpgsqlDataSource> CreateDatabaseAsync(string timeZone = "UTC")
    {
        var name = $"test_{Guid.NewGuid():N}";

        await using var admin = NpgsqlDataSource.Create(_container.GetConnectionString());
        await using var command = admin.CreateCommand($"create database {name}");
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var connectionString = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = name,
            Timezone = timeZone,
            // Lets a test read the password back and hand the connection string to the API
            PersistSecurityInfo = true,
        };
        return NpgsqlDataSource.Create(connectionString);
    }

    /// <summary>Creates a database with the full schema but no partitions.</summary>
    public async Task<NpgsqlDataSource> CreateMigratedDatabaseAsync(string timeZone = "UTC")
    {
        var database = await CreateDatabaseAsync(timeZone);
        SchemaMigrator.Migrate(database);
        return database;
    }
}
