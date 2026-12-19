using System.Text.Json;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Assistant;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Api;

// The Add book assistant: one turn per request. The client sends the person's
// words, the photos (re-sent every turn), the form as it stands and the
// conversation token the last turn gave it; the server runs the tool loop and
// answers with the reply, the proposed field changes and the next token. The
// request names no tool and no URL: which tools exist and what they reach is
// the server's alone (AddBookAssistantTools).
public static class AssistantEndpoints
{
    // A window of its own: one turn is one request, so it takes one permit
    // however many tool and model calls it makes (at most six tool calls a turn,
    // see AnthropicAddBookAssistant). Like the AI window it guards against a
    // client loop, and AiUsage records what each model call cost.
    public const string RateLimitPolicy = "assistant-turns";
    public const int PermitLimit = 10;
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    internal const int MaxMessageLength = 2000;
    // The draft is sent to the model and carried in the conversation token, so it is capped on its own.
    // Fourteen short fields come to well under 1 KiB; 16 KiB leaves room for long notes and many authors.
    internal const int MaxDraftLength = 16 * 1024;
    internal const int MaxConversationLength = 1024 * 1024;
    internal const long MaxTurnRequestBytes = LookupEndpoints.MaxPhotoRequestBytes + 2 * 1024 * 1024;

    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        // Form reading, antiforgery and the cross-site defence as for
        // /api/lookups/photo (see LookupEndpoints).
        app.MapPost("/assistant/add-book/turns", RunTurnAsync)
            .AddEndpointFilter(RequireSignedInAsync)
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxTurnRequestBytes))
            .Accepts<AddBookAssistantTurnForm>("multipart/form-data")
            .RequireRateLimiting(RateLimitPolicy)
            .WithName("RunAddBookAssistantTurn")
            .Produces<AddBookAssistantTurnResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return app;
    }

    // Easy Auth signs every request in before it reaches the app and names the
    // user in this header; a request without it did not come through Easy Auth.
    // Local development runs without Easy Auth, so there it is not required.
    internal static ValueTask<object?> RequireSignedInAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()
            && string.IsNullOrWhiteSpace(http.Request.Headers[Telemetry.UserActivityProcessor.PrincipalNameHeader]))
            return ValueTask.FromResult<object?>(Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Sign in required",
                detail: "Sign in to use the assistant."));
        return next(context);
    }

    internal static async Task<IResult> RunTurnAsync(
        HttpRequest request,
        [FromServices] AddBookAssistantFactory factory,
        [FromServices] AddBookConversationProtector protector,
        [FromServices] IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> jsonOptions,
        [FromServices] ILogger<AddBookAssistantTurnResponse> logger,
        CancellationToken ct)
    {
        var assistant = factory.Create();
        if (assistant is null)
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The assistant is not available",
                detail: "The Add book assistant needs Anthropic, which is not configured.");

        var (form, formProblem) = await ApiProblemDetails.ReadFormAsync(request, ct);
        if (formProblem is not null) return formProblem;

        // Only the five named fields are read; any other field is ignored.
        var message = form!["message"].ToString().Trim();
        if (message.Length == 0)
            return ApiProblemDetails.Invalid("message", "Say something to the assistant.");
        if (message.Length > MaxMessageLength)
            return ApiProblemDetails.Invalid("message", $"Use at most {MaxMessageLength} characters.");

        var draft = new AddBookDraft();
        var draftJson = form["draft"].ToString();
        if (draftJson.Length > MaxDraftLength)
            return ApiProblemDetails.Invalid("draft", $"Use at most {MaxDraftLength} characters.");
        if (draftJson.Length > 0)
        {
            try
            {
                draft = JsonSerializer.Deserialize<AddBookDraft>(draftJson, jsonOptions.Value.SerializerOptions) ?? draft;
            }
            catch (JsonException)
            {
                return ApiProblemDetails.Invalid("draft", "The draft must be the form's fields as JSON.");
            }
        }

        AddBookWaiting? waiting = null;
        var waitingJson = form["waiting"].ToString();
        if (waitingJson.Length > 0)
        {
            try
            {
                waiting = JsonSerializer.Deserialize<AddBookWaiting>(waitingJson, jsonOptions.Value.SerializerOptions);
            }
            catch (JsonException)
            {
                return ApiProblemDetails.Invalid("waiting", "The waiting proposals must be JSON.");
            }
        }

        // The service refuses more than four photos; the count is checked here first.
        var (photos, photoProblem) = await LookupEndpoints.ReadJpegPhotosAsync(
            form, "photos", minCount: 0, BookPhotoMatcher.MaxPhotos, ct);
        if (photoProblem is not null) return photoProblem;

        AddBookAssistantTranscript? transcript = null;
        var token = form["conversation"].ToString();
        if (token.Length > 0
            && (token.Length > MaxConversationLength || !protector.TryUnprotect(token, out transcript)))
            return ApiProblemDetails.Invalid("conversation", "This conversation has expired or is not valid. Start a new one.");

        AddBookAssistantReply reply;
        try
        {
            reply = await assistant.RunTurnAsync(
                new AddBookAssistantTurn(message, photos!.Select(Convert.ToBase64String).ToList(), draft, transcript, waiting), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Add book assistant turn failed");
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "AI request failed",
                detail: "The assistant could not answer; try again.");
        }

        return Results.Ok(new AddBookAssistantTurnResponse(
            reply.Reply, reply.Changes, protector.Protect(reply.Transcript), reply.Cover, reply.Crop, reply.Set));
    }
}

/// <summary>The multipart body of an assistant turn, for the API document only:
/// the handler reads the form itself, after the cross-site filter.
/// <see cref="Draft"/> is the form's fields as JSON (an <c>AddBookDraft</c>);
/// <see cref="Conversation"/> is the token the previous turn returned, absent on
/// the first; <see cref="Waiting"/> is what waits under "Waiting for you" as JSON
/// (an <c>AddBookWaiting</c>); <see cref="Photos"/> are up to four JPEGs.</summary>
public sealed record AddBookAssistantTurnForm(
    string Message, string? Draft = null, string? Conversation = null, IFormFileCollection? Photos = null,
    string? Waiting = null);

/// <summary><see cref="Conversation"/> is opaque: send it back with the next turn.
/// It lasts two hours. <see cref="Cover"/> and <see cref="Crop"/> are the turn's
/// offers, each null when it made none; neither is applied until the person takes it.</summary>
public sealed record AddBookAssistantTurnResponse(
    string Reply, IReadOnlyList<ProposedFieldChange> Changes, string Conversation,
    ProposedCover? Cover = null, ProposedCrop? Crop = null,
    ProposedSet? Set = null);
