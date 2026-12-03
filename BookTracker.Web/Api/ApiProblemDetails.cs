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

    internal static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
