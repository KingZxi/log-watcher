using System.Net.Http.Headers;
using LogWatcher.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace LogWatcher.Api.Tests;

/// <summary>
/// Runs the real API, against the given database and a clock that the test controls.
/// </summary>
public sealed class ApiFactory(
    NpgsqlDataSource database,
    DateTimeOffset now,
    int queueCapacity = 100,
    string? logDirectory = null,
    IReadOnlyDictionary<string, string>? settings = null)
    : WebApplicationFactory<Program>
{
    public FakeTimeProvider Clock { get; } = new(now);

    /// <summary>What the API has logged so far.</summary>
    public IReadOnlyList<FakeLogRecord> Logs => Services.GetFakeLogCollector().GetSnapshot();

    /// <summary>Creates a client that sends a new API key for the given source.</summary>
    public async Task<HttpClient> CreateClientForAsync(string source)
    {
        var client = CreateClient();
        var (_, key) = await Services.GetRequiredService<ApiKeyStore>()
            .CreateAsync(source, TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", database.ConnectionString);
        builder.UseSetting("RetentionDays", "2");
        builder.UseSetting("IngestQueueCapacity", $"{queueCapacity}");
        builder.UseSetting("LogDirectory", logDirectory);
        foreach (var (name, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(name, value);
        }

        builder.ConfigureTestServices(services => services
            .AddSingleton<TimeProvider>(Clock)
            .AddFakeLogging());
    }
}
