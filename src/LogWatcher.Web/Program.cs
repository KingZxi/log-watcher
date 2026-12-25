using LogWatcher.Storage;
using LogWatcher.Telemetry;
using LogWatcher.Web.Components;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
builder.AddLogFiles("web");
builder.AddMetricsAndTraces("web");

builder.Services.AddRazorComponents();
builder.Services.AddHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services => NpgsqlDataSource.Create(
    services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Set the ConnectionStrings:Postgres setting.")));
builder.Services.AddSingleton<ApiKeyStore>();
builder.Services.AddSingleton<LogSearch>();

var app = builder.Build();

// Log lines can contain anything, including HTML. Blazor already shows them as plain text.
// This is a second lock on the door: the browser won't run any script on the page.
app.Use((context, next) =>
{
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'none'; style-src 'self'; img-src 'self'; form-action 'self'; base-uri 'self'; frame-ancestors 'none'";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    return next(context);
});

app.UseExceptionHandler("/error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapHealthChecks("/health").ShortCircuit().DisableHttpMetrics();
app.MapStaticAssets();
app.MapRazorComponents<App>();

await app.RunAsync();
