using DbUp;
using DbUp.Postgresql;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>
/// Brings the database up to date by running the SQL files in <c>Migrations/</c> that haven't run yet.
/// </summary>
/// <remarks>
/// Files run in name order and are recorded by name, so add a new file instead of editing or renaming an old one.
/// </remarks>
public static class SchemaMigrator
{
    // Any number works, as long as nothing else in this database uses it
    private const long LockId = 5_164_001;

    public static void Migrate(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        // If two copies of the app start together, the second waits here until the first has finished.
        // The lock goes when the transaction ends, even if the app crashes.
        using var connection = dataSource.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = new NpgsqlCommand($"select pg_advisory_xact_lock({LockId})", connection, transaction);
        command.ExecuteNonQuery();

        var result = DeployChanges.To
            .PostgresqlDatabase(new PostgresqlConnectionManager(dataSource))
            .WithScriptsEmbeddedInAssembly(typeof(SchemaMigrator).Assembly)
            .WithTransactionPerScript()
            .WithVariablesDisabled()
            .LogToNowhere()
            .Build()
            .PerformUpgrade();

        if (!result.Successful)
        {
            throw new InvalidOperationException(
                $"Database migration failed in {result.ErrorScript?.Name ?? "setup"}.", result.Error);
        }
    }
}
