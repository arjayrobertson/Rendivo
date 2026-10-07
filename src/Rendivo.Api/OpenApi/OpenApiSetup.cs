using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

namespace Rendivo.Api.OpenApi;

internal static class OpenApiSetup
{
    public const string BearerScheme = "Bearer";

    /// <summary>The OpenAPI document, with the bearer token scheme on every endpoint that requires sign-in.</summary>
    public static IServiceCollection AddRendivoOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "Rendivo API";
                document.Info.Description =
                    "Rendivo — booked for you. A multi-tenant booking platform for small service businesses.";

                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "The `accessToken` from registering, signing in, or switching tenant.",
                };

                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                if (metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(BearerScheme, context.Document)] = [],
                    });
                }

                return Task.CompletedTask;
            });
        });
}
