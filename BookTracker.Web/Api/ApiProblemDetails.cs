using BookTracker.Application;
using BookTracker.Data;

namespace BookTracker.Web.Api;

// The one place an /api exception becomes a response. It is an endpoint filter
// on the api group, not an app-wide exception handler, so the Blazor app's own
// error page is untouched. Any other exception keeps propagating (a 500 whose
// message is never sent).
public static class ApiProblemDetails
{
    internal static async ValueTask<object?> MapExceptionsAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (NotFoundException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: ex.Message);
        }
        catch (DomainRuleException ex)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: ex.Message);
        }
    }

    // Reads a JSON body inside the handler, which runs after the group's filters,
    // so a body the serializer refuses (a missing JsonRequired member, a null for
    // a non-nullable enum, malformed JSON) is a validation problem like every
    // other 400 here. Parameter binding would answer with a bare 400 instead, and
    // before the cross-site filter had a say.
    internal static async Task<(T? Body, IResult? Problem)> ReadBodyAsync<T>(HttpContext context, CancellationToken ct)
        where T : class
    {
        var options = context.RequestServices
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()
            .Value.SerializerOptions;
        if (!context.Request.HasJsonContentType())
            return (null, Results.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "Unsupported media type",
                detail: "Send the body as application/json."));
        try
        {
            return (await context.Request.ReadFromJsonAsync<T>(options, ct), null);
        }
        catch (System.Text.Json.JsonException ex)
        {
            var field = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "body" : ex.Path.TrimStart('$', '.');
            return (null, Invalid(field, "A required field is missing or has a value of the wrong type."));
        }
    }

    internal static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
