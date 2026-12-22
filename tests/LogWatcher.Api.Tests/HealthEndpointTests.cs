using System.Net;

namespace LogWatcher.Api.Tests;

public sealed class HealthEndpointTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Health_ReturnsHealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = api.CreateClient();

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(cancellationToken));
    }
}
