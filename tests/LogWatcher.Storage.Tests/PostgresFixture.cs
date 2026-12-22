using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(LogWatcher.Storage.Tests.PostgresFixture))]

namespace LogWatcher.Storage.Tests;

/// <summary>
/// One Postgres container shared by every test. Each test creates its own database in it.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // Same image as compose.yaml
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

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
