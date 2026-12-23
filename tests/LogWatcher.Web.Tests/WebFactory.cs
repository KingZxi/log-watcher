using LogWatcher.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace LogWatcher.Web.Tests;

/// <summary>
/// Runs the real web app, against the given database and a clock that stands still.
/// </summary>
public sealed class WebFactory(string connectionString, DateTimeOffset now) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", connectionString);
        builder.ConfigureTestServices(services => services
            .AddSingleton<TimeProvider>(new FakeTimeProvider(now))
            .AddSingleton(provider => new LogSearch(provider.GetRequiredService<Npgsql.NpgsqlDataSource>())
            {
                TimeLimit = TimeSpan.FromSeconds(1),
            }));
    }
}
