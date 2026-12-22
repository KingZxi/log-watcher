using System.Text;
using Npgsql;

namespace LogWatcher.Storage.Tests;

public sealed class ApiKeyStoreTests(PostgresFixture postgres)
{
    [Fact]
    public async Task FindSource_ReturnsTheSourceTheKeyWasCreatedFor()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new ApiKeyStore(database);
        var trimmer = await store.CreateAsync("trimmer", TestContext.Current.CancellationToken);
        var portfolio = await store.CreateAsync("portfolio", TestContext.Current.CancellationToken);

        Assert.Equal("trimmer", await store.FindSourceAsync(trimmer.Key, TestContext.Current.CancellationToken));
        Assert.Equal("portfolio", await store.FindSourceAsync(portfolio.Key, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("lw_wrong")]
    [InlineData("' or true --")]
    public async Task FindSource_WithAnUnknownKey_ReturnsNull(string key)
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new ApiKeyStore(database);
        await store.CreateAsync("trimmer", TestContext.Current.CancellationToken);

        Assert.Null(await store.FindSourceAsync(key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Revoke_StopsOnlyThatKey()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new ApiKeyStore(database);
        var old = await store.CreateAsync("trimmer", TestContext.Current.CancellationToken);
        var replacement = await store.CreateAsync("trimmer", TestContext.Current.CancellationToken);

        Assert.True(await store.RevokeAsync(old.Id, TestContext.Current.CancellationToken));

        Assert.Null(await store.FindSourceAsync(old.Key, TestContext.Current.CancellationToken));
        Assert.Equal("trimmer", await store.FindSourceAsync(replacement.Key, TestContext.Current.CancellationToken));
        Assert.False(await store.RevokeAsync(old.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Create_NeverStoresTheKeyItself()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var (_, key) = await new ApiKeyStore(database).CreateAsync("trimmer", TestContext.Current.CancellationToken);

        await using var command = database.CreateCommand(
            "select row_to_json(api_keys)::text, position($1 in key_hash) from api_keys");
        command.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = Encoding.UTF8.GetBytes(key) });
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain(key, reader.GetString(0), StringComparison.Ordinal);
        Assert.Equal(0, reader.GetInt32(1));
    }

    [Theory]
    [InlineData("trimmer", true)]
    [InlineData("log-watcher.api_2", true)]
    [InlineData("", false)]
    [InlineData("-trimmer", false)]
    [InlineData("Trimmer", false)]
    [InlineData("my app", false)]
    [InlineData("trimmer\n", false)]
    public void IsValidSource_AllowsSimpleLowercaseNames(string source, bool expected) =>
        Assert.Equal(expected, ApiKeyStore.IsValidSource(source));

    [Fact]
    public void IsValidSource_AllowsUpTo64Characters()
    {
        Assert.True(ApiKeyStore.IsValidSource(new string('a', 64)));
        Assert.False(ApiKeyStore.IsValidSource(new string('a', 65)));
    }
}
