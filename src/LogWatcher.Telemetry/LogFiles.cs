using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Compact;

namespace LogWatcher.Telemetry;

/// <summary>
/// Writes the logs of our own services to files, where the agent can find them. That way Log Watcher
/// shows its own logs as well.
/// </summary>
public static class LogFiles
{
    private const int MaxFileBytes = 10 * 1024 * 1024;
    private const int MaxFiles = 7;

    /// <summary>
    /// Starts a new file of JSON lines every day in the directory from the <c>LogDirectory</c> setting.
    /// Without that setting, logs only go to the console.
    /// </summary>
    /// <param name="builder">The service that writes the logs.</param>
    /// <param name="app">Its name, which starts the file names and is in every line.</param>
    public static void AddLogFiles(this IHostApplicationBuilder builder, string app)
    {
        if (builder.Configuration["LogDirectory"] is not { Length: > 0 } directory)
        {
            return;
        }

        var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.WithProperty("App", app)
            .WriteTo.File(
                new CompactJsonFormatter(),
                Path.Join(directory, $"{app}-.log"),
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: MaxFileBytes,
                retainedFileCountLimit: MaxFiles)
            .CreateLogger();

        // Not with AddSerilog, because that ignores the Logging settings and logs everything. The API would
        // log a line for each batch it gets, which would be in the next batch, and so on forever.
        builder.Services.AddSingleton<ILoggerProvider>(_ => new SerilogLoggerProvider(logger, dispose: true));
    }
}
