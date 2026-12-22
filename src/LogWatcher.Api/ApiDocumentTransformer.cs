using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace LogWatcher.Api;

/// <summary>
/// Fills in what the OpenAPI document can't work out by itself: a proper title, and that requests need an API key.
/// </summary>
public sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Title = "Log Watcher API";
        document.AddComponent(ApiKeyAuthenticationHandler.SchemeName, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "The key of the app that sends the logs, made with `keys add`.",
        });
        document.Security =
        [
            new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(ApiKeyAuthenticationHandler.SchemeName, document)] = [],
            },
        ];
        return Task.CompletedTask;
    }
}
