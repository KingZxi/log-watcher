namespace LogWatcher.Storage.Tests;

public sealed class AlertStoreTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Start_WhileTheSameAlertIsOpen_DoesNothing()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new AlertStore(database);

        var first = await store.StartAsync("quiet: shop", "It's quiet", Now, Token);
        var second = await store.StartAsync("quiet: shop", "It's still quiet", Now.AddMinutes(1), Token);

        Assert.Equal(new Alert(1, "quiet: shop", "It's quiet", Now, EndedAt: null), first);
        Assert.Null(second);
        Assert.Single(await store.ListAsync(10, Token));
    }

    [Fact]
    public async Task End_ClosesTheAlert_SoThatItCanStartAgain()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new AlertStore(database);
        await store.StartAsync("quiet: shop", "It's quiet", Now, Token);

        var ended = await store.EndAsync("quiet: shop", Now.AddMinutes(5), Token);

        Assert.Equal(Now.AddMinutes(5), ended?.EndedAt);
        Assert.Null(await store.EndAsync("quiet: shop", Now.AddMinutes(6), Token));
        Assert.NotNull(await store.StartAsync("quiet: shop", "It's quiet again", Now.AddMinutes(7), Token));
    }

    [Fact]
    public async Task EndAllExcept_EndsAlertsOfRulesThatAreGone()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var store = new AlertStore(database);
        await store.StartAsync("quiet: shop", "It's quiet", Now, Token);
        await store.StartAsync("quiet: blog", "It's quiet", Now, Token);

        await store.EndAllExceptAsync(["quiet: blog"], Now.AddMinutes(1), Token);

        // Open ones come first, although the other one is just as new
        Assert.Equal(
            [("quiet: blog", null), ("quiet: shop", Now.AddMinutes(1))],
            (await store.ListAsync(10, Token)).Select(alert => (alert.Rule, alert.EndedAt)));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
}
