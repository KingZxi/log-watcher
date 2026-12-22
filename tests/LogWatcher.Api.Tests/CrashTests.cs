using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using Npgsql;
using Testcontainers.PostgreSql;

namespace LogWatcher.Api.Tests;

/// <summary>
/// Breaks things while logs are coming in, and checks that every line still ends up saved exactly once.
/// </summary>
public sealed class CrashTests(PostgresFixture postgres)
{
    // If lines do get lost, a test would wait for them forever
    private const int Timeout = 60_000;

    [Fact(Timeout = Timeout)]
    public async Task ApiIsKilledWhileSaving_EveryLineIsSavedOnce()
    {
        const int Lines = 80_000;
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        using var api = new ApiProcess(database);
        using var client = await CreateClientAsync(database, api.Address);
        var senders = new Senders(client);

        await api.StartAsync();
        var sending = senders.SendAsync(Lines);
        foreach (var lines in new[] { 20_000, 40_000, 60_000 })
        {
            await WaitForLinesAsync(database, lines, sending);
            await api.KillAsync();
            await api.StartAsync();
        }

        await sending.WaitAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(senders.Refusals);
        Assert.Equal((Lines, Lines), await CountLinesAsync(database));
    }

    /// <summary>
    /// The hardest moment to crash: the lines are saved, but the sender never hears about it.
    /// Hitting it by chance is rare, so this makes Postgres pause in the middle of the commit.
    /// </summary>
    [Fact(Timeout = Timeout)]
    public async Task ApiIsKilledBetweenSavingAndAnswering_TheRepeatIsntSavedAgain()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await ExecuteAsync(database, """
            create function wait_for_test() returns trigger language plpgsql as
            $$ begin perform pg_advisory_xact_lock(1); return null; end $$;

            create constraint trigger pause_commit after insert on ingested_batches
            deferrable initially deferred for each row execute function wait_for_test();
            """);
        using var api = new ApiProcess(database);
        using var client = await CreateClientAsync(database, api.Address);
        var batch = new IngestRequest("laptop", [new IngestLine("Line 1")], BatchId: Guid.CreateVersion7());

        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var pause = new NpgsqlCommand("select pg_advisory_lock(1)", connection);
        await pause.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        await api.StartAsync();
        var unanswered = PostAsync(client, batch);
        await WaitUntilWorkerIsHeldUpAsync(database);
        await api.KillAsync();
        await Assert.ThrowsAsync<HttpRequestException>(() => unanswered);

        // Postgres doesn't know that the API is gone, so it finishes the commit
        await using var resume = new NpgsqlCommand("select pg_advisory_unlock(1)", connection);
        await resume.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(database, "exists (select from logs)");

        await api.StartAsync();
        using var repeated = await PostAsync(client, batch);

        Assert.Equal(
            new IngestResponse(Saved: 0),
            await repeated.Content.ReadFromJsonAsync<IngestResponse>(TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), await CountLinesAsync(database));
    }

    [Fact(Timeout = Timeout)]
    public async Task ApiIsStopped_FinishesTheBatchesItAlreadyHasFirst()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no SIGTERM.");

        const int Batches = 5;
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        using var api = new ApiProcess(database);
        using var client = await CreateClientAsync(database, api.Address);
        await api.StartAsync();

        // Hold the worker up by locking the table. It takes the first batch, and the rest wait in the queue.
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("lock table logs", connection, transaction);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        var requests = Enumerable.Range(0, Batches)
            .Select(batch => PostAsync(client, new IngestRequest("laptop", [new IngestLine($"Line {batch}")])))
            .ToList();
        await WaitUntilWorkerIsHeldUpAsync(database);
        await Task.Delay(500, TestContext.Current.CancellationToken);

        api.SendSigterm();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        Assert.All(await Task.WhenAll(requests), response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(0, await api.WaitForExitAsync());
        Assert.Equal((Batches, Batches), await CountLinesAsync(database));
    }

    [Fact(Timeout = Timeout)]
    public async Task PostgresStopsForAWhile_EveryLineIsSavedOnceItsBack()
    {
        const int Lines = 40_000;
        // A server of its own, because the other tests need theirs. The port has to stay the same after a restart.
        await using var server = new PostgreSqlBuilder(PostgresFixture.Image)
            .WithPortBinding(ApiProcess.GetFreePort(), PostgreSqlBuilder.PostgreSqlPort)
            .Build();
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var database = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(server.GetConnectionString()) { PersistSecurityInfo = true });
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = await api.CreateClientForAsync("trimmer");
        var senders = new Senders(client);

        var sending = senders.SendAsync(Lines);
        await WaitForLinesAsync(database, Lines / 4, sending);
        await server.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, "/health"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await GetStatusAsync(client, "/ready"));
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await server.StartAsync(TestContext.Current.CancellationToken);
        await sending.WaitAsync(TestContext.Current.CancellationToken);
        // This test's own connections broke as well, so start with new ones
        database.Clear();

        // The API kept answering, and only ever told the senders to wait
        Assert.Equal([HttpStatusCode.ServiceUnavailable], senders.Refusals.Keys);
        Assert.Equal((Lines, Lines), await CountLinesAsync(database));
    }

    private static async Task<HttpClient> CreateClientAsync(NpgsqlDataSource database, Uri address)
    {
        var (_, key) = await new ApiKeyStore(database).CreateAsync("trimmer", TestContext.Current.CancellationToken);
        return new HttpClient
        {
            BaseAddress = address,
            DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", key) },
        };
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, IngestRequest batch) =>
        client.PostAsJsonAsync(
            new Uri("/api/ingest", UriKind.Relative), batch, TestContext.Current.CancellationToken);

    private static async Task<HttpStatusCode> GetStatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(
            new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static Task WaitUntilWorkerIsHeldUpAsync(NpgsqlDataSource database) => WaitUntilAsync(database, """
        exists (
            select from pg_stat_activity
            where datname = current_database() and wait_event_type = 'Lock')
        """);

    private static async Task WaitUntilAsync(NpgsqlDataSource database, string condition)
    {
        await using var command = database.CreateCommand($"select {condition}");
        while (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is not true)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static async Task WaitForLinesAsync(NpgsqlDataSource database, int lines, Task sending)
    {
        while ((await CountLinesAsync(database)).Saved < lines && !sending.IsCompleted)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private static async Task<(long Saved, long Different)> CountLinesAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("select count(*), count(distinct message) from logs");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        return (reader.GetInt64(0), reader.GetInt64(1));
    }
}
