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
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Servers = [];
                document.Info.Title = "Bookcase API";
                return Task.CompletedTask;
            });
        });

    public static void MapApiDocument(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
            app.MapOpenApi(Path);
    }
}
