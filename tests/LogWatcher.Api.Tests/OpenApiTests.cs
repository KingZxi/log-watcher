using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace LogWatcher.Api.Tests;

public sealed class OpenApiTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Document_ExplainsHowToSendLogs()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = api.CreateClient();

        var document = await client.GetFromJsonAsync<JsonNode>(
            new Uri("/openapi/v1.json", UriKind.Relative), TestContext.Current.CancellationToken);

        var responses = document!["paths"]!["/api/ingest"]!["post"]!["responses"]!.AsObject();
        Assert.Equal(["200", "400", "401", "413", "429", "503"], responses.Select(response => response.Key));
        Assert.Equal("bearer", (string?)document["components"]!["securitySchemes"]!["ApiKey"]!["scheme"]);

        // The descriptions come from the doc comments in the code
        var message = document["components"]!["schemas"]!["IngestLine"]!["properties"]!["message"]!;
        Assert.Equal("The text of the line.", (string?)message["description"]);
    }
}
