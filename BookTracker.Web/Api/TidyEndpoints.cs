using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Tidy;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// The Tidy-up page for the Vue front end, mirroring TidyViewModel. The run
// history comes with what the start form needs (the kinds that have a
// strategy and the default and largest limits); a run is started, and a
// running one stopped, through the Application commands. A run already running
// or already ended is a 409 and an unknown run or proposal a 404, both through
// the group's exception filter. Accepting or rejecting a proposal answers 200
// with its TidyDecisionResult even when the decision failed, since the page
// shows that error on the row; accepting or rejecting several answers one result per id.
// A suggestion about a book shows the book as it stands now: GET
// /tidy/proposals/books answers one summary per such book for the same filter.
// Kinds and states are their names (any case), never a number or a list.
public static class TidyEndpoints
{
    public static IEndpointRouteBuilder MapTidyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/tidy/runs", GetRunsAsync)
            .WithName("GetTidyRuns")
            .Produces<TidyRunsResponse>();
        app.MapPost("/tidy/runs", StartRunAsync)
            .Accepts<StartTidyRunRequest>("application/json")
            .WithName("StartTidyRun")
            .Produces<StartTidyRunResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/tidy/runs/{id:int}/stop", StopRunAsync)
            .WithName("StopTidyRun")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/tidy/proposals", GetProposalsAsync)
            .WithName("GetTidyProposals")
            .Produces<IReadOnlyList<TidyProposalRow>>()
            .ProducesValidationProblem();
        app.MapGet("/tidy/proposals/books", GetProposalBooksAsync)
            .WithName("GetTidyProposalBooks")
            .Produces<IReadOnlyList<TidyProposalBook>>()
            .ProducesValidationProblem();
        app.MapPost("/tidy/proposals/accept", AcceptManyAsync)
            .Accepts<AcceptTidyProposalsRequest>("application/json")
            .WithName("AcceptTidyProposals")
            .Produces<IReadOnlyList<TidyDecisionResult>>()
            .ProducesValidationProblem();
        app.MapPost("/tidy/proposals/reject", RejectManyAsync)
            .Accepts<RejectTidyProposalsRequest>("application/json")
            .WithName("RejectTidyProposals")
            .Produces<IReadOnlyList<TidyDecisionResult>>()
            .ProducesValidationProblem();
        app.MapPost("/tidy/proposals/{id:int}/accept", AcceptAsync)
            .WithName("AcceptTidyProposal")
            .Produces<TidyDecisionResult>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/tidy/proposals/{id:int}/reject", RejectAsync)
            .WithName("RejectTidyProposal")
            .Produces<TidyDecisionResult>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    internal static async Task<IResult> GetRunsAsync(
        IDispatcher dispatcher,
        IEnumerable<TidyStrategyRegistration> strategies,
        [FromServices] TidyRunPricing pricing,
        CancellationToken ct)
    {
        var kinds = strategies.Select(s => s.Kind).Distinct().Order().ToList();
        var runs = await dispatcher.Query(new GetTidyRuns(pricing.Prices), ct);
        return Results.Ok(new TidyRunsResponse(
            kinds, TidyRunDefaults.PilotBookLimit, TidyRunDefaults.FirstDollarLimit, TidyRun.MaxDollarLimit, runs));
    }

    // The limits are checked here as TidyRun.Start checks them (a given dollar
    // limit after rounding to the cent), so a bad limit is a 400 and only a run
    // already running reaches the 409. An absent or null dollar limit is none;
    // a given one is also a 400 when a default model has no price.
    internal static async Task<IResult> StartRunAsync(
        HttpContext context,
        IDispatcher dispatcher,
        IEnumerable<TidyStrategyRegistration> strategies,
        [FromServices] TidyRunPricing pricing,
        CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<StartTidyRunRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        if (string.IsNullOrWhiteSpace(request.Kind))
            return ApiProblemDetails.Invalid("kind", "A kind is required.");
        if (!TryParseName<TidyProposalKind>(request.Kind, out var kind))
            return ApiProblemDetails.Invalid("kind", "Use the name of a tidy-up kind.");
        if (!strategies.Any(s => s.Kind == kind))
            return ApiProblemDetails.Invalid("kind", "No tidy-up is available for this kind.");

        if (request.DollarLimit is { } dollarLimit)
        {
            var cents = decimal.Round(dollarLimit, 2, MidpointRounding.AwayFromZero);
            if (cents <= 0m || cents > TidyRun.MaxDollarLimit)
                return ApiProblemDetails.Invalid("dollarLimit", $"Use more than zero and at most {TidyRun.MaxDollarLimit:0.00}.");
            if (pricing.DollarLimitRefusal() is { } refusal)
                return ApiProblemDetails.Invalid("dollarLimit", refusal);
        }
        if (request.BookLimit < 1)
            return ApiProblemDetails.Invalid("bookLimit", "Use at least one book.");

        var id = await dispatcher.Send(new StartTidyRun(kind, request.DollarLimit, request.BookLimit), ct);
        return TypedResults.Created((string?)null, new StartTidyRunResponse(id));
    }

    internal static async Task<IResult> StopRunAsync(int id, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new StopTidyRun(id), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> GetProposalsAsync(
        string? kind, string? state, IDispatcher dispatcher, CancellationToken ct)
    {
        var (filter, problem) = ParseProposalFilter(kind, state);
        if (problem is not null) return problem;
        return Results.Ok(await dispatcher.Query(new GetTidyProposals(filter.Kind, filter.State), ct));
    }

    internal static async Task<IResult> GetProposalBooksAsync(
        string? kind, string? state, IDispatcher dispatcher, CancellationToken ct)
    {
        var (filter, problem) = ParseProposalFilter(kind, state);
        if (problem is not null) return problem;
        return Results.Ok(await dispatcher.Query(new GetTidyProposalBooks(filter.Kind, filter.State), ct));
    }

    // The optional kind and state query parameters both proposal reads take;
    // a given one must be a defined name.
    private static ((TidyProposalKind? Kind, TidyProposalState? State) Filter, IResult? Problem) ParseProposalFilter(
        string? kind, string? state)
    {
        TidyProposalKind? kindFilter = null;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            if (!TryParseName<TidyProposalKind>(kind, out var parsed))
                return (default, ApiProblemDetails.Invalid("kind", "Use the name of a tidy-up kind."));
            kindFilter = parsed;
        }

        TidyProposalState? stateFilter = null;
        if (!string.IsNullOrWhiteSpace(state))
        {
            if (!TryParseName<TidyProposalState>(state, out var parsed))
                return (default, ApiProblemDetails.Invalid("state", "Use the name of a proposal state."));
            stateFilter = parsed;
        }

        return ((kindFilter, stateFilter), null);
    }

    internal static async Task<IResult> AcceptAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Send(new AcceptTidyProposal(id), ct));

    internal static async Task<IResult> RejectAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Send(new RejectTidyProposal(id), ct));

    internal static async Task<IResult> AcceptManyAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AcceptTidyProposalsRequest>(context, ct);
        if (problem is not null) return problem;
        if (ValidateIds(request?.Ids) is { } invalid) return invalid;

        return Results.Ok(await dispatcher.Send(new AcceptTidyProposals(request!.Ids!), ct));
    }

    internal static async Task<IResult> RejectManyAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RejectTidyProposalsRequest>(context, ct);
        if (problem is not null) return problem;
        if (ValidateIds(request?.Ids) is { } invalid) return invalid;

        return Results.Ok(await dispatcher.Send(new RejectTidyProposals(request!.Ids!), ct));
    }

    private static IResult? ValidateIds(List<int>? ids)
    {
        if (ids is not { Count: > 0 })
            return ApiProblemDetails.Invalid("ids", "At least one id is required.");
        if (ids.Any(id => id <= 0))
            return ApiProblemDetails.Invalid("ids", "Every id must be above zero.");
        return null;
    }

    // A defined name in any case; a number or a comma list is not accepted.
    private static bool TryParseName<TEnum>(string? text, out TEnum value) where TEnum : struct, Enum
    {
        value = default;
        text = text?.Trim();
        return !string.IsNullOrEmpty(text)
            && !text.All(char.IsDigit)
            && !text.Contains(',')
            && Enum.TryParse(text, ignoreCase: true, out value)
            && Enum.IsDefined(value);
    }
}

public sealed record TidyRunsResponse(
    IReadOnlyList<TidyProposalKind> AvailableKinds,
    int PilotBookLimit,
    decimal FirstDollarLimit,
    decimal MaxDollarLimit,
    IReadOnlyList<TidyRunRow> Runs);

/// <summary>A run to start; an absent or null dollar limit is none.</summary>
public sealed record StartTidyRunRequest(string? Kind, int BookLimit, decimal? DollarLimit = null);

public sealed record StartTidyRunResponse(int Id);

public sealed record AcceptTidyProposalsRequest(List<int>? Ids);

public sealed record RejectTidyProposalsRequest(List<int>? Ids);
