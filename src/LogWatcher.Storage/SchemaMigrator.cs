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
    public static void Migrate(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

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
