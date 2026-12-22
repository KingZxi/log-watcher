using System.Text.Json.Serialization;
using LogWatcher.Api;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", timeout: TimeSpan.FromSeconds(3));
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<ApiDocumentTransformer>());
builder.Services.AddProblemDetails();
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
builder.Services.AddSingleton<ApiKeyStore>();
builder.Services.AddSingleton<LogWriter>();
builder.Services.AddSingleton<PartitionManager>();
builder.Services.AddHostedService<MaintenanceService>();
builder.Services.AddHostedService<IngestWorker>();

var app = builder.Build();

SchemaMigrator.Migrate(app.Services.GetRequiredService<NpgsqlDataSource>());

if (args is ["keys", .. var keysArguments])
{
    var command = new KeysCommand(app.Services.GetRequiredService<ApiKeyStore>(), Console.Out, Console.Error);
    return await command.RunAsync(keysArguments);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRequestDecompression();

// Two separate questions. A database outage makes the API not ready, but restarting it wouldn't help.
// They skip the API key check, which needs the database.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).ShortCircuit();
app.MapHealthChecks("/ready").ShortCircuit();
app.MapOpenApi();
app.MapIngest();

await app.RunAsync();
return 0;
