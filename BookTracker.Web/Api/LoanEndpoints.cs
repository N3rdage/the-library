using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Formatting;
using BookTracker.Application.Loans;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// Lending for the Vue front end: what LendDialogViewModel's ConfirmAsync and
// SuggestBorrowersAsync and BookDetailViewModel's ReturnLoanAsync do. The
// calendar download is LoanCalendarEndpoints.
public static class LoanEndpoints
{
    public static IEndpointRouteBuilder MapLoanEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/loans", LendAsync)
            .Accepts<LendRequest>("application/json")
            .WithName("LendCopies")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/loans/{loanId:int}/return", ReturnAsync)
            .WithName("ReturnLoan")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/loans/borrowers", GetBorrowersAsync)
            .WithName("GetBorrowerNames")
            .Produces<string[]>();
        return app;
    }

    // An over-long name is a 400. A missing copy is the filter's 404; a copy already lent or removed, or a
    // due date before the lent-on date, is its 409.
    internal static async Task<IResult> LendAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<LendRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (request.CopyIds is null || request.CopyIds.Length == 0)
            return ApiProblemDetails.Invalid("copyIds", "At least one copy is required.");
        var borrower = request.BorrowerName?.Trim();
        if (string.IsNullOrEmpty(borrower))
            return ApiProblemDetails.Invalid("borrowerName", "A borrower's name is required.");
        if (ApiProblemDetails.TooLong("borrowerName", borrower, Loan.BorrowerNameMaxLength) is { } tooLong)
            return tooLong;

        await dispatcher.Send(new LendCopies(request.CopyIds, borrower, request.LentOn, request.DueOn), ct);
        return Results.NoContent();
    }

    // A missing loan is the filter's 404; one already returned, or returned
    // before it was lent, is its 409.
    internal static async Task<IResult> ReturnAsync(
        int loanId, IDispatcher dispatcher, TimeProvider clock, CancellationToken ct)
    {
        await dispatcher.Send(new ReturnLoan(loanId, LoanDates.Today(clock)), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> GetBorrowersAsync(string? prefix, IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetBorrowerNames(prefix), ct));
}

public sealed record LendRequest(int[]? CopyIds, string? BorrowerName, [property: JsonRequired] DateOnly LentOn, DateOnly? DueOn);
