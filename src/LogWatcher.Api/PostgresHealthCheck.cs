using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace LogWatcher.Api;

/// <summary>
/// Checks that Postgres answers. Without it the API can't save or check anything.
/// </summary>
public sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("select 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException exception)
        {
            // Docker asks every few seconds, so leave the stack trace out of the log
            return HealthCheckResult.Unhealthy(exception.Message);
        }
    }
}
