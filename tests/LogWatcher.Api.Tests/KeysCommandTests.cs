using LogWatcher.Storage;

namespace LogWatcher.Api.Tests;

public sealed class KeysCommandTests(PostgresFixture postgres)
{
    [Fact]
    public async Task AddListRevoke_ManageAKeyFromStartToFinish()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new ApiKeyStore(database);

        var added = await RunAsync(store, "add", "trimmer");
        var key = Assert.Single(
            added.Output.Split('\n', StringSplitOptions.TrimEntries),
            line => line.StartsWith("lw_", StringComparison.Ordinal));
        Assert.Equal(0, added.ExitCode);
        Assert.Equal("trimmer", await store.FindSourceAsync(key, TestContext.Current.CancellationToken));

        var listed = await RunAsync(store, "list");
        Assert.Matches(@"1\s+trimmer\s+\d{4}-\d\d-\d\d\s+active", listed.Output);
        Assert.DoesNotContain(key, listed.Output, StringComparison.Ordinal);

        Assert.Equal(0, (await RunAsync(store, "revoke", "1")).ExitCode);
        Assert.Null(await store.FindSourceAsync(key, TestContext.Current.CancellationToken));
        Assert.Matches(@"1\s+trimmer\s+\d{4}-\d\d-\d\d\s+revoked", (await RunAsync(store, "list")).Output);
    }

    [Fact]
    public async Task AddToAFile_OnlyCreatesAKeyIfTheOneInTheFileDoesNotWork()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new ApiKeyStore(database);
        var file = Path.Join(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var first = await RunAsync(store, "add", "trimmer", "--to", file);
            var key = (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Trim();
            Assert.Equal(0, first.ExitCode);
            Assert.DoesNotContain(key, first.Output, StringComparison.Ordinal);
            Assert.Equal("trimmer", await store.FindSourceAsync(key, TestContext.Current.CancellationToken));

            await RunAsync(store, "add", "trimmer", "--to", file);
            Assert.Equal(key, (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Trim());

            await RunAsync(store, "revoke", "1");
            await RunAsync(store, "add", "trimmer", "--to", file);
            Assert.NotEqual(key, (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Trim());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData(2, "Usage")]
    [InlineData(2, "Usage", "add")]
    [InlineData(2, "Usage", "add", "trimmer", "--to")]
    [InlineData(2, "Usage", "revoke", "one")]
    [InlineData(2, "Usage", "delete", "1")]
    [InlineData(2, "source name", "add", "My App")]
    [InlineData(1, "no active key", "revoke", "7")]
    public async Task Mistakes_ExplainWhatWentWrong(int expectedExitCode, string expectedError, params string[] arguments)
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();

        var result = await RunAsync(new ApiKeyStore(database), arguments);

        Assert.Equal(expectedExitCode, result.ExitCode);
        Assert.Contains(expectedError, result.Errors, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    private static async Task<(int ExitCode, string Output, string Errors)> RunAsync(
        ApiKeyStore store, params string[] arguments)
    {
        await using var output = new StringWriter();
        await using var errors = new StringWriter();
        var exitCode = await new KeysCommand(store, output, errors)
            .RunAsync(arguments, TestContext.Current.CancellationToken);
        return (exitCode, output.ToString(), errors.ToString());
    }
}
