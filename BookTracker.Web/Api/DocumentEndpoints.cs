using BookTracker.Web.Services;

namespace BookTracker.Web.Api;

// The shipped markdown documents (user guide, style guide) for the Vue front end,
// rendered by the same service as the Blazor pages. Only the fixed names on the
// service's allow-list are served; any other name is a 404.
public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/documents/{name}", Get)
            .WithName("GetDocument")
            .Produces<DocumentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    internal static IResult Get(string name, HttpContext context)
    {
        // Resolved here, not as a parameter, so a host that maps the api group without the
        // markdown service (most endpoint tests) still starts.
        var document = context.RequestServices.GetRequiredService<IMarkdownDocumentService>().Get(name);
        return document is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That document does not exist.")
            : Results.Ok(new DocumentResponse(
                document.Name == "style-guide" ? "Style guide" : "User manual",
                document.Html,
                document.Headings.Select(h => new DocumentHeading(h.Text, h.Id)).ToList()));
    }
}

public sealed record DocumentHeading(string Text, string Id);

public sealed record DocumentResponse(string Title, string Html, IReadOnlyList<DocumentHeading> Headings);
