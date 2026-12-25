using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using LogWatcher.Api;
using LogWatcher.Api.Alerts;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using LogWatcher.Telemetry;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.AddLogFiles("api");
builder.AddMetricsAndTraces("api", IngestTelemetry.Name);

builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", timeout: TimeSpan.FromSeconds(3));
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<ApiDocumentTransformer>());
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    // Both mean "not right now", so tell the sender when to try again
    if (context.ProblemDetails.Status is StatusCodes.Status429TooManyRequests or StatusCodes.Status503ServiceUnavailable)
    {
        context.HttpContext.Response.Headers.RetryAfter = "1";
    }
});
builder.Services.AddExceptionHandler<DatabaseUnavailableHandler>();
builder.Services.AddRequestDecompression();
builder.Services.AddSingleton(TimeProvider.System);

// Refuse requests where a required field is missing or null, or where a number is written as text
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    options.SerializerOptions.RespectNullableAnnotations = true;
    options.SerializerOptions.RespectRequiredConstructorParameters = true;
});

// By default a broken request is a 400 in production but a 500 in development
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

// A request stays open until its lines are saved, so when saving is slow the open requests pile up.
// Past the limit they're turned away before they're read, or each one would take up memory.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(IngestEndpoint.OpenRequestsPolicy, context => RateLimitPartition.GetConcurrencyLimiter(
        partitionKey: IngestEndpoint.OpenRequestsPolicy,
        _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = context.RequestServices.GetRequiredService<IngestQueue>().Capacity,
        }));
});

builder.Services.AddAuthorization();
builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);

builder.Services.AddSingleton(services => NpgsqlDataSource.Create(
    services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Set the ConnectionStrings:Postgres setting.")));
builder.Services.AddSingleton(services => new RetentionPolicy(
    services.GetRequiredService<IConfiguration>().GetValue("RetentionDays", defaultValue: 14)));
builder.Services.AddSingleton(services => new IngestQueue(
    services.GetRequiredService<IConfiguration>().GetValue("IngestQueueCapacity", defaultValue: 100)));
builder.Services.AddSingleton<IngestTelemetry>();
builder.Services.AddSingleton<ApiKeyStore>();
builder.Services.AddSingleton<LogWriter>();
builder.Services.AddSingleton<PartitionManager>();
builder.Services.AddHostedService<MaintenanceService>();
builder.Services.AddHostedService<IngestWorker>();
builder.Services.AddSingleton(services => AlertOptions.Read(services.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<AlertStore>();
builder.Services.AddSingleton<LogActivity>();
builder.Services.AddHostedService<AlertService>();

var app = builder.Build();

SchemaMigrator.Migrate(app.Services.GetRequiredService<NpgsqlDataSource>());

if (args is ["keys", .. var keysArguments])
{
    var command = new KeysCommand(app.Services.GetRequiredService<ApiKeyStore>(), Console.Out, Console.Error);
    return await command.RunAsync(keysArguments);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseRequestDecompression();

// Two separate questions. A database outage makes the API not ready, but restarting it wouldn't help.
// They skip the API key check, which needs the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).ShortCircuit().DisableHttpMetrics();
app.MapHealthChecks("/ready").ShortCircuit().DisableHttpMetrics();
app.MapOpenApi();
app.MapIngest();

await app.RunAsync();
return 0;
