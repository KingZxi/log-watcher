using LogWatcher.Api;
using LogWatcher.Storage;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddSingleton(services => NpgsqlDataSource.Create(
    services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Set the ConnectionStrings:Postgres setting.")));
builder.Services.AddSingleton(services => new RetentionPolicy(
    services.GetRequiredService<IConfiguration>().GetValue("RetentionDays", defaultValue: 14)));
builder.Services.AddSingleton<ApiKeyStore>();
builder.Services.AddSingleton<PartitionManager>();
builder.Services.AddHostedService<PartitionMaintenanceService>();

var app = builder.Build();

SchemaMigrator.Migrate(app.Services.GetRequiredService<NpgsqlDataSource>());

if (args is ["keys", .. var keysArguments])
{
    var command = new KeysCommand(app.Services.GetRequiredService<ApiKeyStore>(), Console.Out, Console.Error);
    return await command.RunAsync(keysArguments);
}

app.MapHealthChecks("/health");

await app.RunAsync();
return 0;
