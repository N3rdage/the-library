using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Loans;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The lend, return and borrower-suggestion endpoints behind a TestServer, with
// the commands captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class LoanEndpointsTests
{
    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2026, 3, 10, 14, 30, 0, TimeSpan.Zero)));

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage Send(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task AssertBadRequestProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(400, (await ReadAsync(response)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Lend_dispatchesLendCopiesWithTheTrimmedName()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4, 5 }, borrowerName = "  Ann ", lentOn = "2026-03-09", dueOn = "2026-04-01" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<LendCopies>(c => c.CopyIds.SequenceEqual(new[] { 4, 5 }) && c.BorrowerName == "Ann"
                && c.LentOn == new DateOnly(2026, 3, 9) && c.DueOn == new DateOnly(2026, 4, 1)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_withoutADueDate_sendsNone()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = "Ann", lentOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<LendCopies>(c => c.DueOn == null), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Lend_withABlankName_is400Problem(string name)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = name, lentOn = "2026-03-09" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_withANameOverTheLimit_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = new string('a', Loan.BorrowerNameMaxLength + 1), lentOn = "2026-03-09" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_withANameAtTheLimit_isAccepted()
    {
        var name = new string('a', Loan.BorrowerNameMaxLength);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = $" {name} ", lentOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<LendCopies>(c => c.BorrowerName == name), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_withNoCopies_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = Array.Empty<int>(), borrowerName = "Ann", lentOn = "2026-03-09" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_withoutALentOnDate_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = "Ann" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lend_aMissingCopy_is404()
    {
        _dispatcher.Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Copy 4 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = "Ann", lentOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("A copy that is already lent out cannot be lent again.")]
    [InlineData("A copy that has been removed from the collection cannot be lent.")]
    [InlineData("The due date cannot be before the lent date.")]
    public async Task Lend_aRefusedRule_is409WithItsMessage(string rule)
    {
        _dispatcher.Send(Arg.Any<LendCopies>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException(rule)));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans",
            new { copyIds = new[] { 4 }, borrowerName = "Ann", lentOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(rule, (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Return_dispatchesReturnLoanDatedTodayInMelbourne()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans/8/return"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<ReturnLoan>(c => c.LoanId == 8 && c.ReturnedOn == new DateOnly(2026, 3, 11)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Return_anUnknownLoan_is404()
    {
        _dispatcher.Send(Arg.Any<ReturnLoan>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Loan 8 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans/8/return"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Return_aLoanAlreadyReturned_is409()
    {
        _dispatcher.Send(Arg.Any<ReturnLoan>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("The loan has already been returned.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/loans/8/return"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Borrowers_listsTheSuggestionsForThePrefix()
    {
        _dispatcher.Query(Arg.Is<GetBorrowerNames>(q => q.Prefix == "an"), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>)["Ann", "Andy"]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/loans/borrowers?prefix=an"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Ann", "Andy"], (await ReadAsync(response)).EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    [Fact]
    public async Task Borrowers_withoutAPrefix_asksForAllOfThem()
    {
        _dispatcher.Query(Arg.Any<GetBorrowerNames>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>)[]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/loans/borrowers"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(Arg.Is<GetBorrowerNames>(q => q.Prefix == null), Arg.Any<CancellationToken>());
    }
}
