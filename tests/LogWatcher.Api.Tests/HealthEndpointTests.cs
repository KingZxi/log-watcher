using System.Net;

namespace LogWatcher.Api.Tests;

public sealed class HealthEndpointTests(PostgresFixture postgres)
{
    // What they say while Postgres is down is checked in CrashTests
    [Theory]
    [InlineData("/health")]
    [InlineData("/ready")]
    public async Task HealthAndReady_WhenEverythingWorks_ReturnHealthy(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(cancellationToken));
    }
}
