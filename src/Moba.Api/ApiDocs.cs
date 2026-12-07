using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Moba.Api.Auth;
using Moba.Api.Matches;
using Scalar.AspNetCore;

namespace Moba.Api;

// API docs: the OpenAPI document (/openapi/v1.json) and the Scalar page to read and try the endpoints (/scalar).
// On in Development, or anywhere with "ApiDocs:Enabled" = true (env ApiDocs__Enabled, set in the local docker-compose).
// Keep it off on a public server: the page itself is harmless, but there's no reason to hand out a map of the API.
public static class ApiDocs
{
    const string SessionScheme = "Session";
    const string ServerKeyScheme = "GameServerKey";

    // Marks endpoints that need the game server's key, so the docs can show it.
    public sealed class RequiresGameServerKey;

    public static void AddApiDocs(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "MOBA API";
                document.Info.Description = "Accounts, settings and match history for the MOBA game. "
                    + "Errors always look like `{\"error\": \"code\", \"message\": \"Text to show the player\"}`.";
                // The order the groups appear in on the page.
                document.Tags = new HashSet<OpenApiTag>(
                    new[] { "Account", "Matches", "Game server", "Admin", "Status" }.Select(name => new OpenApiTag { Name = name }));
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[SessionScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    Description = "The token from POST /auth/register or POST /auth/login.",
                };
                document.Components.SecuritySchemes[ServerKeyScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = MatchEndpoints.ServerKeyHeader,
                    Description = "GAME_SERVER_KEY. Only the game server has it.",
                };
                return Task.CompletedTask;
            });

            // Show which endpoints need a session token or the server key.
            options.AddOperationTransformer((operation, context, _) =>
            {
                IList<object> metadata = context.Description.ActionDescriptor.EndpointMetadata;
                string? scheme = metadata.OfType<RequiresGameServerKey>().Any() ? ServerKeyScheme
                    : metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any() ? SessionScheme
                    : null;
                if (scheme != null)
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(scheme, context.Document)] = [],
                    });
                }
                return Task.CompletedTask;
            });
        });
    }

    public static void MapApiDocs(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("ApiDocs:Enabled")) return;

        app.MapOpenApi();
        // Without Scalar's cloud extras (share, SDK, deploy, AI agent, MCP) and telemetry: just the docs.
        app.MapScalarApiReference(options => options
            .WithTitle("MOBA API")
            .AddPreferredSecuritySchemes(SessionScheme)
            .HideDeveloperTools()
            .DisableAgent()
            .DisableMcp()
            .DisableTelemetry());
    }
}
