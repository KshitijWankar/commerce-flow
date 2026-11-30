using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace CommerceFlow.ServiceDefaults;

public static class ApiDocumentation
{
    public static void AddCommerceApiDocumentation(this WebApplicationBuilder builder, string owner)
    {
        builder.Services.AddOpenApi(options =>
        {
            options.AddOperationTransformer((operation, context, _) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                var policies = metadata.OfType<IAuthorizeData>().Select(x => x.Policy ?? x.Roles ?? "authenticated").Distinct().ToArray();
                var protectedOperation = policies.Length > 0 && !metadata.OfType<IAllowAnonymous>().Any();
                operation.Description = $"{owner} API. " + (protectedOperation ? "Requires bearer authentication; policies: " + string.Join(", ", policies) + ". Ownership and current session validation remain enforced." : "Anonymous operation.");
                operation.Responses ??= new OpenApiResponses();
                foreach (var (code, description) in new[] { ("400", "Invalid request (Problem Details)."), ("409", "Conflict or stale version. Preserve the original operation identity when retrying."), ("429", "Rate limit exceeded."), ("503", "Dependency unavailable; retain the original operation identity.") })
                    operation.Responses.TryAdd(code, new OpenApiResponse { Description = description });
                if (protectedOperation)
                {
                    operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Missing, expired or revoked authentication." });
                    operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Role or scope does not permit this operation." });
                    // The reference is attached in the document transformer, once its owner exists.
                }
                return Task.CompletedTask;
            });
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "CommerceFlow " + owner;
                document.Info.Description = "Secured local demonstration; payments and mail are simulated. Use Authorization: Bearer <token>. Browser cookies are confined to MVC, which requires antiforgery tokens. Atomic v1 and opt-in Distributed v2 use separate datasets. Never use real payment credentials.";
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
                { ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" } };
                foreach (var path in document.Paths.Values)
                foreach (var operation in path.Operations?.Values.AsEnumerable() ?? Enumerable.Empty<OpenApiOperation>())
                    if (operation.Responses?.ContainsKey("401") == true)
                    {
                        operation.Security ??= [];
                        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] });
                    }
                return Task.CompletedTask;
            });
        });
    }
}
