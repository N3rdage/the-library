using System.Reflection;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace BookTracker.Web.Api;

// The OpenAPI document of the /api group, served in Development only. A copy is
// committed as bookcase-ui/src/api/openapi.json, which the Vue front end
// generates its types from; ApiDocumentTests keeps the two in step.
public static class ApiDocument
{
    public const string Path = "/openapi/v1.json";

    public static IServiceCollection AddApiDocument(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.ShouldInclude = description =>
                description.RelativePath?.StartsWith("api/", StringComparison.Ordinal) == true;
            options.AddSchemaTransformer(MarkNullableItems);
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Servers = [];
                document.Info.Title = "Bookcase API";
                return Task.CompletedTask;
            });
        });

    // The generator types list items from the element type alone, so a property such as
    // IReadOnlyList<string?> would come out as an array of plain strings. Mark the items
    // nullable the way the document marks a nullable scalar.
    internal static Task MarkNullableItems(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.JsonPropertyInfo?.AttributeProvider is PropertyInfo property
            && schema.Items is OpenApiSchema items
            && items.Type is { } type
            && !type.HasFlag(JsonSchemaType.Null))
        {
            var nullability = new NullabilityInfoContext().Create(property);
            var element = nullability.ElementType ?? nullability.GenericTypeArguments.FirstOrDefault();
            if (element?.ReadState == NullabilityState.Nullable)
                items.Type = type | JsonSchemaType.Null;
        }
        return Task.CompletedTask;
    }

    public static void MapApiDocument(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
            app.MapOpenApi(Path);
    }
}
