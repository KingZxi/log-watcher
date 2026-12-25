using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace LogWatcher.Telemetry;

/// <summary>
/// Sends numbers (how many requests, how fast) and traces (what happened during one request) to the tools
/// that draw them, with OpenTelemetry.
/// </summary>
public static class MetricsAndTraces
{
    /// <summary>
    /// Measures web requests, database queries and .NET itself. Where to send it is in the standard
    /// OpenTelemetry settings, such as <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>. Without any, nothing is measured.
    /// </summary>
    /// <param name="builder">The service to measure.</param>
    /// <param name="app">Its name.</param>
    /// <param name="ownNames">The names of its own meters and activity sources.</param>
    public static void AddMetricsAndTraces(this IHostApplicationBuilder builder, string app, params string[] ownNames)
    {
        // The exporter would send everything to localhost if it isn't told where to
        if (!builder.Configuration.AsEnumerable().Any(setting =>
            setting.Key.StartsWith("OTEL_EXPORTER_OTLP_", StringComparison.OrdinalIgnoreCase)
            && setting.Key.EndsWith("ENDPOINT", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(app))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter("System.Runtime", "Npgsql")
                .AddMeter(ownNames))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                {
                    // Docker asks for these every few seconds
                    options.Filter = context => context.Request.Path.Value is not ("/health" or "/ready");
                    // Blazor would start a second trace for the same request
                    options.EnableRazorComponentsSupport = false;
                })
                .AddSource("Npgsql")
                .AddSource(ownNames))
            .UseOtlpExporter();
    }
}
