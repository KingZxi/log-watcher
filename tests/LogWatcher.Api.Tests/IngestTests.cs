using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LogWatcher.Api.Tests;

public sealed class IngestTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);
    private static readonly Uri Url = new("/api/ingest", UriKind.Relative);

    private const string BodyWithId = """
        { "batchId": "0199f2a4-6d0e-7c31-9a55-3f1f0c2b7d10", "host": "laptop", "lines": [{ "message": "hello" }] }
        """;

    [Fact]
    public async Task Ingest_SavesEveryLineBeforeAnswering()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var response = await PostAsync(client, """
            {
              "host": "laptop",
              "source": "someone-else",
              "lines": [
                {
                  "timestamp": "2026-12-22T09:29:58Z",
                  "level": "warn",
                  "message": "Low on space",
                  "attributes": { "disk": "C:", "freeGb": 1.5, "tags": ["a", "b"], "broken": "\ud83c" }
                },
                { "message": "No time or level" }
              ]
            }
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"saved":2}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(
            [
                """2026-12-22 09:29:58|2026-12-22 09:30:00|4|trimmer|laptop|Low on space|{"disk": "C:", "tags": "[\"a\", \"b\"]", "broken": "\"\\ud83c\"", "freeGb": "1.5"}""",
                "2026-12-22 09:30:00|2026-12-22 09:30:00|0|trimmer|laptop|No time or level|",
            ],
            await ReadLogsAsync(database));
    }

    [Fact]
    public async Task Ingest_ManyRequestsAtOnce_SavesEveryLineOnce()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(request => client.PostAsJsonAsync(
            Url,
            new IngestRequest("laptop", [.. Enumerable.Range(0, 200).Select(line => new IngestLine($"{request}-{line}"))]),
            TestContext.Current.CancellationToken)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(10_000, await CountAsync(database, "count(*)"));
        Assert.Equal(10_000, await CountAsync(database, "count(distinct message)"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer")]
    [InlineData("Bearer lw_wrong")]
    [InlineData("Basic dXNlcjpwYXNz")]
    public async Task Ingest_WithoutAValidKey_IsRefused(string? authorization)
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);

        using var response = await PostAsync(client, """{ "host": "laptop", "lines": [{ "message": "hello" }] }""");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal(0, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_WithARevokedKey_IsRefused()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");
        await api.Services.GetRequiredService<ApiKeyStore>().RevokeAsync(1, TestContext.Current.CancellationToken);

        using var response = await PostAsync(client, """{ "host": "laptop", "lines": [{ "message": "hello" }] }""");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "lines": [] }""")]
    [InlineData("""{ "host": "", "lines": [{ "message": "hello" }] }""")]
    [InlineData("""{ "host": "laptop", "lines": [null] }""")]
    [InlineData("""{ "host": "laptop", "lines": [{ "level": "info" }] }""")]
    [InlineData("""{ "host": "laptop", "lines": [{ "message": null }] }""")]
    [InlineData("""{ "host": "laptop", "lines": [{ "message": "hello", "timestamp": "yesterday" }] }""")]
    [InlineData("""{ "host": "laptop", "lines": [{ "message": "half an emoji \ud83c" }] }""")]
    [InlineData("""{ "batchId": "7", "host": "laptop", "lines": [{ "message": "hello" }] }""")]
    [InlineData("""
        { "batchId": "00000000-0000-0000-0000-000000000000", "host": "laptop", "lines": [{ "message": "hello" }] }
        """)]
    public async Task Ingest_WithABrokenRequest_IsRefusedWithoutSavingAnything(string body)
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var response = await PostAsync(client, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_ZippedRequest_IsUnzipped()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var content = Zip("""{ "host": "laptop", "lines": [{ "message": "hello" }] }""");
        using var response = await client.PostAsync(Url, content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountAsync(database, "count(*)"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ingest_TooBig_IsRefusedEvenWhenItsSmallZipped(bool zipped)
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        // The in-memory test server doesn't enforce size limits, so use the real one
        api.UseKestrel(0);
        using var client = await api.CreateClientForAsync("trimmer");

        var body = $$"""{ "host": "laptop", "lines": [{ "message": "{{new string('a', IngestEndpoint.MaxRequestBytes)}}" }] }""";
        using HttpContent content = zipped ? Zip(body) : new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(Url, content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_VeryLongMessage_IsCutAndMarked()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var response = await client.PostAsJsonAsync(
            Url,
            new IngestRequest("laptop", [new IngestLine(new string('a', 70_000)), new IngestLine("short")]),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            IngestEndpoint.MaxMessageLength,
            await CountAsync(database, "max(length(message)) filter (where attributes->>'original_length' = '70000')"));
        Assert.Equal(1, await CountAsync(database, "count(*) filter (where message = 'short' and attributes is null)"));
    }

    [Fact]
    public async Task Ingest_MessageThatWasAlreadyCut_KeepsItsRealLength()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var response = await PostAsync(client, $$"""
            { "host": "laptop", "lines": [{ "message": "{{new string('a', 70_000)}}", "attributes": { "original_length": 5000000 } }] }
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountAsync(database, "count(*) filter (where attributes->>'original_length' = '5000000')"));
    }

    [Fact]
    public async Task Ingest_UnknownLevel_IsKeptAsAnAttribute()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        using var response = await PostAsync(client, """
            { "host": "laptop", "lines": [{ "message": "one", "level": "loud" }, { "message": "two", "level": " " }] }
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountAsync(database, "count(*) filter (where severity = 0 and attributes->>'level' = 'loud')"));
        Assert.Equal(1, await CountAsync(database, "count(*) filter (where severity = 0 and attributes is null)"));
    }

    [Fact]
    public async Task Ingest_WhenTooManyRequestsAreOpen_RefusesMoreWithoutReadingThem()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now, queueCapacity: 1);
        using var client = await api.CreateClientForAsync("trimmer");

        // The first request stays open while the worker is stuck
        await using var logsLock = await LogsLock.TakeAsync(database);
        var first = PostAsync(client, BodyWithId);
        await LogsLock.WaitUntilWorkerIsStuckAsync(database);

        // Reading this one would make it a 400
        using var refused = await PostAsync(client, "not json");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), refused.Headers.RetryAfter?.Delta);
        Assert.False(first.IsCompleted);

        await logsLock.ReleaseAsync();
        Assert.Equal(HttpStatusCode.OK, (await first).StatusCode);
        Assert.Equal(1, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_WhenSendersGaveUpButTheirBatchesFillTheQueue_AsksTheNextOneToWait()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now, queueCapacity: 1);
        using var impatient = await api.CreateClientForAsync("trimmer");
        impatient.Timeout = TimeSpan.FromSeconds(2);
        const string Body = """{ "host": "laptop", "lines": [{ "message": "hello" }] }""";

        // The worker gets stuck with the first batch, and the second one fills the queue
        await using var logsLock = await LogsLock.TakeAsync(database);
        await Assert.ThrowsAsync<TaskCanceledException>(() => PostAsync(impatient, Body));
        await Assert.ThrowsAsync<TaskCanceledException>(() => PostAsync(impatient, Body));

        using var refused = await PostAsync(impatient, Body);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), refused.Headers.RetryAfter?.Delta);
    }

    [Fact]
    public async Task Ingest_WhenSavingFails_AsksTheSenderToRetryAndThenRecovers()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");

        await ExecuteAsync(database, "alter table logs rename to hidden");
        using var failed = await PostAsync(client, BodyWithId);
        await ExecuteAsync(database, "alter table hidden rename to logs");
        using var retried = await PostAsync(client, BodyWithId);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), failed.Headers.RetryAfter?.Delta);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(1, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_BatchThatPostgresRefuses_DoesntHoldUpTheOthers()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("trimmer");
        await ExecuteAsync(database, "alter table logs add check (message <> 'refused')");

        // The worker gets stuck with the first batch, so the rest are saved together afterwards
        await using var logsLock = await LogsLock.TakeAsync(database);
        string[] messages = ["first", "good", "refused", "also good"];
        var requests = messages
            .Select(message => client.PostAsJsonAsync(
                Url, new IngestRequest("laptop", [new IngestLine(message)]), TestContext.Current.CancellationToken))
            .ToList();
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await logsLock.ReleaseAsync();

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK],
            (await Task.WhenAll(requests)).Select(response => response.StatusCode));
        Assert.Equal(3, await CountAsync(database, "count(*)"));
    }

    [Fact]
    public async Task Ingest_SameBatchSentAgain_IsOnlySavedOnce()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var trimmer = await api.CreateClientForAsync("trimmer");
        using var portfolio = await api.CreateClientForAsync("portfolio");

        Assert.Equal("""{"saved":1}""", await PostAndReadAsync(trimmer, BodyWithId));
        Assert.Equal("""{"saved":0}""", await PostAndReadAsync(trimmer, BodyWithId));
        Assert.Equal("""{"saved":1}""", await PostAndReadAsync(portfolio, BodyWithId));

        Assert.Equal(1, await CountAsync(database, "count(*) filter (where source = 'trimmer')"));
        Assert.Equal(1, await CountAsync(database, "count(*) filter (where source = 'portfolio')"));
    }

    [Fact]
    public async Task Ingest_SenderGivesUpWaitingAndSendsAgain_IsOnlySavedOnce()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var impatient = await api.CreateClientForAsync("trimmer");
        impatient.Timeout = TimeSpan.FromSeconds(2);
        using var client = await api.CreateClientForAsync("trimmer");

        // Saving takes longer than the sender is willing to wait
        await using var logsLock = await LogsLock.TakeAsync(database);
        await Assert.ThrowsAsync<TaskCanceledException>(() => PostAsync(impatient, BodyWithId));

        var again = PostAndReadAsync(client, BodyWithId);
        await logsLock.ReleaseAsync();

        Assert.Equal("""{"saved":0}""", await again);
        Assert.Equal(1, await CountAsync(database, "count(*)"));
    }

    private static async Task<string> PostAndReadAsync(HttpClient client, string json)
    {
        using var response = await PostAsync(client, json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await client.PostAsync(Url, content, TestContext.Current.CancellationToken);
    }

    private static ByteArrayContent Zip(string json)
    {
        using var zipped = new MemoryStream();
        using (var gzip = new GZipStream(zipped, CompressionLevel.Fastest))
        {
            gzip.Write(Encoding.UTF8.GetBytes(json));
        }

        var content = new ByteArrayContent(zipped.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<long> CountAsync(NpgsqlDataSource database, string expression)
    {
        await using var command = database.CreateCommand($"select ({expression})::bigint from logs");
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<List<string>> ReadLogsAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("""
            select concat_ws('|', timestamp::timestamp, received_at::timestamp, severity, source, host, message,
                coalesce(attributes::text, ''))
            from logs order by timestamp, id
            """);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var lines = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }
}
