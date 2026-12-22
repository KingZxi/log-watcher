using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Npgsql;

namespace LogWatcher.Api.Tests;

/// <summary>
/// Runs the real API in a process of its own, so that a test can kill it and start it again.
/// </summary>
public sealed class ApiProcess(NpgsqlDataSource database) : IDisposable
{
    private Process? _process;

    /// <summary>Where the API listens. It's the same after a restart.</summary>
    public Uri Address { get; } = new($"http://127.0.0.1:{GetFreePort()}");

    /// <summary>Starts the API and waits until it answers.</summary>
    public async Task StartAsync()
    {
        _process?.Dispose();

        // The build puts the API next to the tests
        _process = Process.Start(new ProcessStartInfo("dotnet", ["LogWatcher.Api.dll"])
        {
            WorkingDirectory = AppContext.BaseDirectory,
            Environment =
            {
                ["ASPNETCORE_URLS"] = Address.ToString(),
                ["ConnectionStrings__Postgres"] = database.ConnectionString,
                ["Logging__LogLevel__Default"] = "Warning",
            },
        })!;

        using var client = new HttpClient();
        while (true)
        {
            try
            {
                await client.GetAsync(new Uri(Address, "/health"), TestContext.Current.CancellationToken);
                return;
            }
            catch (HttpRequestException) when (!_process.HasExited)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>Ends the process on the spot, like a crash or a power cut.</summary>
    public async Task KillAsync()
    {
        _process!.Kill();
        await _process.WaitForExitAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Asks the process to stop, the way that Docker does.</summary>
    public void SendSigterm()
    {
        using var kill = Process.Start("kill", ["-TERM", $"{_process!.Id}"]);
    }

    /// <summary>Waits until the process has stopped by itself.</summary>
    /// <returns>The exit code.</returns>
    public async Task<int> WaitForExitAsync()
    {
        await _process!.WaitForExitAsync(TestContext.Current.CancellationToken);
        return _process.ExitCode;
    }

    public void Dispose()
    {
        // Does nothing if it has already stopped
        _process?.Kill();
        _process?.Dispose();
    }

    /// <summary>Finds a port that nothing is using.</summary>
    public static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
