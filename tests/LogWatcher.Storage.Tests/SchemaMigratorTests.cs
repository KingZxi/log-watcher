using Npgsql;

namespace LogWatcher.Storage.Tests;

public sealed class SchemaMigratorTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migrate_OnEmptyDatabase_CreatesLogsPartitionedByTimestamp()
    {
        await using var database = await postgres.CreateDatabaseAsync();

        SchemaMigrator.Migrate(database);

        await using var command = database.CreateCommand("select pg_get_partkeydef('logs'::regclass)");
        Assert.Equal(
            "RANGE (\"timestamp\")",
            await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Migrate_RunAgain_ChangesNothing()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var before = await CountAppliedMigrationsAsync(database);

        SchemaMigrator.Migrate(database);

        Assert.True(before > 0);
        Assert.Equal(before, await CountAppliedMigrationsAsync(database));
    }

    private static async Task<long> CountAppliedMigrationsAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("select count(*) from schemaversions");
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
