using BookTracker.Application;
using BookTracker.Data;
using Microsoft.AspNetCore.Http.Metadata;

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

    // A value past its column's length would reach the database as a 500; null
    // when the trimmed text fits.
    internal static IResult? TooLong(string field, string? value, int max) =>
        value?.Trim().Length > max
            ? Invalid(field, $"Use at most {max} characters.")
            : null;

    // The first over-long field of those given, as (field, value, max).
    internal static IResult? FirstTooLong(params (string Field, string? Value, int Max)[] fields) =>
        fields.Select(f => TooLong(f.Field, f.Value, f.Max)).FirstOrDefault(p => p is not null);

    // Multipart bodies are read here, after the group's cross-site filter, not by
    // parameter binding, which would read the whole body before the filter ran.
    // The route's RequestSizeLimitAttribute is enforced by the server's body-size
    // feature (Kestrel has one, TestServer does not), so a declared length over
    // it is also refused here, whatever hosts the app.
    internal static async Task<(IFormCollection? Form, IResult? Problem)> ReadFormAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
            return (null, Invalid("body", "Send the body as multipart/form-data."));
        var limit = request.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize;
        if (request.ContentLength > limit)
            return (null, Results.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Request too large",
                detail: "The upload is larger than this route accepts."));
        try
        {
            return (await request.ReadFormAsync(ct), null);
        }
        catch (InvalidDataException)
        {
            return (null, Invalid("body", "The form could not be read."));
        }
    }

    internal static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
