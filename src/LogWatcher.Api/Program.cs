using LogWatcher.Api;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using Microsoft.AspNetCore.Authentication;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableHandler>();
builder.Services.AddRequestDecompression();
builder.Services.AddSingleton(TimeProvider.System);

// Refuse requests where a required field is missing or null
builder.Services.ConfigureHttpJsonOptions(options =>
{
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

app.MapHealthChecks("/health");
app.MapIngest();

await app.RunAsync();
return 0;
