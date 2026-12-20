using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Series;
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
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The series endpoints behind a TestServer, with the queries and commands
// captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class SeriesEndpointsTests
{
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
        builder.Services.AddSingleton(TimeProvider.System);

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

    private static async Task AssertBadRequestProblemAsync(HttpResponseMessage response, string? field = null)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        if (field is not null)
            Assert.Equal(1, problem.GetProperty("errors").GetProperty(field).GetArrayLength());
    }

    [Fact]
    public async Task List_passesSearchAndTypeToTheQuery()
    {
        IReadOnlyList<SeriesListItem> rows = [new(1, "Discworld", "Terry Pratchett", SeriesType.Collection, 12, null)];
        _dispatcher.Query(Arg.Any<GetSeriesList>(), Arg.Any<CancellationToken>()).Returns(rows);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Get, "/api/series?search=disc&type=collection"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal("Discworld", json[0].GetProperty("name").GetString());
        Assert.Equal("Collection", json[0].GetProperty("type").GetString());
        await _dispatcher.Received(1).Query(
            Arg.Is<GetSeriesList>(q => q.Search == "disc" && q.Type == SeriesType.Collection),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task List_withoutFilters_asksForEverything()
    {
        _dispatcher.Query(Arg.Any<GetSeriesList>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SeriesListItem>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetSeriesList>(q => q.Search == null && q.Type == null), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Saga")]
    [InlineData("1")]
    [InlineData("7")]
    public async Task List_withABadType_is400Problem(string type)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, $"/api/series?type={type}"));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetSeriesList>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Detail_returnsTheSeriesWithItsBooks()
    {
        _dispatcher.Query(Arg.Any<GetSeriesDetail>(), Arg.Any<CancellationToken>()).Returns(new SeriesDetail(
            4, "Foundation", "Isaac Asimov", SeriesType.Series, 7, "Psychohistory",
            [new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null)]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/4"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal("Foundation", json.GetProperty("name").GetString());
        Assert.Equal(7, json.GetProperty("expectedCount").GetInt32());
        Assert.Equal(9, json.GetProperty("books")[0].GetProperty("id").GetInt32());
        await _dispatcher.Received(1).Query(Arg.Is<GetSeriesDetail>(q => q.SeriesId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Detail_ofAMissingSeries_is404Problem()
    {
        _dispatcher.Query(Arg.Any<GetSeriesDetail>(), Arg.Any<CancellationToken>()).Returns((SeriesDetail?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/99"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("That series was not found.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Create_dispatchesCreateSeriesAndReturns201WithALocation()
    {
        _dispatcher.Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>()).Returns(12);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", author = "Isaac Asimov", type = "Series", expectedCount = 7, description = "SF" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/series/12", response.Headers.Location?.OriginalString);
        Assert.Equal(12, (await ReadAsync(response)).GetProperty("id").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateSeries>(c => c.Name == "Foundation" && c.Author == "Isaac Asimov"
                && c.Type == SeriesType.Series && c.ExpectedCount == 7 && c.Description == "SF"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_withABlankName_is400Problem(string name)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name, type = "Series" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withATooLongName_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = new string('n', 301), type = "Series" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withATooLongAuthor_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", author = new string('a', 201), type = "Series" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task Create_withAnExpectedCountBelowOne_is400Problem(int expectedCount)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", type = "Series", expectedCount }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("\"Saga\"")]
    [InlineData("9")]
    [InlineData("null")]
    public async Task Create_withABadType_is400Problem(string typeJson)
    {
        await using var app = await StartAsync();
        var request = Send(HttpMethod.Post, "/api/series");
        request.Content = new StringContent(
            $"{{\"name\":\"Foundation\",\"type\":{typeJson}}}", System.Text.Encoding.UTF8, "application/json");

        var response = await app.GetTestClient().SendAsync(request);

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withAMissingType_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation" }));

        await AssertBadRequestProblemAsync(response);
    }

    [Fact]
    public async Task Create_withADuplicateName_is409WithTheMessage()
    {
        _dispatcher.Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A series named 'Foundation' already exists."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", type = "Series" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A series named 'Foundation' already exists.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Update_dispatchesUpdateSeriesAndReturns204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4",
            new { name = "Discworld", author = "Terry Pratchett", type = "Collection" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateSeries>(c => c.SeriesId == 4 && c.Name == "Discworld" && c.Author == "Terry Pratchett"
                && c.Type == SeriesType.Collection && c.ExpectedCount == null && c.Description == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_withABlankName_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4",
            new { name = " ", type = "Series" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withATooLongDescription_is400OnDescription()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", type = "Series", description = new string('d', SynopsisRules.MaxLength + 1) }));

        await AssertBadRequestProblemAsync(response, "description");
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withADescriptionAtTheLimitAfterTrimming_isAccepted()
    {
        _dispatcher.Send(Arg.Any<CreateSeries>(), Arg.Any<CancellationToken>()).Returns(12);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series",
            new { name = "Foundation", type = "Series", description = "  " + new string('d', SynopsisRules.MaxLength) + "  " }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Update_withATooLongDescription_is400OnDescription()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4",
            new { name = "Foundation", type = "Series", description = new string('d', SynopsisRules.MaxLength + 1) }));

        await AssertBadRequestProblemAsync(response, "description");
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Page_returnsTheReadModel()
    {
        var page = new SeriesPage(
            4, "Foundation", "Isaac Asimov", SeriesType.Series, 3, null, 1, [2, 3], "Gnome Press", 1951, 1951,
            [new SeriesPagePerson("Isaac Asimov", 1)],
            [new SeriesPageBook(9, "Foundation", null, "Isaac Asimov", 1, null, "https://covers/f.jpg", 1951,
                [BookFormat.Hardcover], ["Pauline Baynes"])]);
        _dispatcher.Query(Arg.Any<GetSeriesPage>(), Arg.Any<CancellationToken>()).Returns(page);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/4/page"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal("Foundation", json.GetProperty("name").GetString());
        Assert.Equal(2, json.GetProperty("missingOrders")[0].GetInt32());
        Assert.Equal("Hardcover", json.GetProperty("books")[0].GetProperty("formats")[0].GetString());
        await _dispatcher.Received(1).Query(Arg.Is<GetSeriesPage>(q => q.SeriesId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Page_ofAMissingSeries_is404Problem()
    {
        _dispatcher.Query(Arg.Any<GetSeriesPage>(), Arg.Any<CancellationToken>()).Returns((SeriesPage?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/99/page"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("That series was not found.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Update_ofAMissingSeries_is404Problem()
    {
        _dispatcher.Send(Arg.Any<UpdateSeries>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Series 99 not found."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/99",
            new { name = "Foundation", type = "Series" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_withADuplicateName_is409WithTheMessage()
    {
        _dispatcher.Send(Arg.Any<UpdateSeries>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A series named 'Foundation' already exists."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4",
            new { name = "Foundation", type = "Series" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A series named 'Foundation' already exists.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Delete_dispatchesDeleteSeriesAndReturns204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/series/4"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<DeleteSeries>(c => c.SeriesId == 4 && !c.DeleteBooks), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_withDeleteBooks_passesTheFlagToTheCommand()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/series/4?deleteBooks=true"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<DeleteSeries>(c => c.SeriesId == 4 && c.DeleteBooks), Arg.Any<CancellationToken>());
    }

    private void SeriesExists(params SeriesBookRow[] books) =>
        _dispatcher.Query(Arg.Any<GetSeriesDetail>(), Arg.Any<CancellationToken>()).Returns(
            new SeriesDetail(4, "Foundation", "Isaac Asimov", SeriesType.Series, 7, null, books));

    private void SeriesIsMissing() =>
        _dispatcher.Query(Arg.Any<GetSeriesDetail>(), Arg.Any<CancellationToken>()).Returns((SeriesDetail?)null);

    [Fact]
    public async Task BookCandidates_searchesExcludingTheSeriesBooks()
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        _dispatcher.Query(Arg.Any<SearchBooksForSeries>(), Arg.Any<CancellationToken>())
            .Returns(new List<SeriesBookSearchResult> { new(12, "Second Foundation", "Isaac Asimov", null) });
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/4/book-candidates?q=second"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(12, (await ReadAsync(response))[0].GetProperty("id").GetInt32());
        await _dispatcher.Received(1).Query(
            Arg.Is<SearchBooksForSeries>(q => q.Term == "second" && q.ExcludeIds.SequenceEqual(new[] { 9 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookCandidates_withoutATerm_asksWithABlankTerm()
    {
        SeriesExists();
        _dispatcher.Query(Arg.Any<SearchBooksForSeries>(), Arg.Any<CancellationToken>())
            .Returns(new List<SeriesBookSearchResult>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/4/book-candidates"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(Arg.Is<SearchBooksForSeries>(q => q.Term == ""), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookCandidates_ofAMissingSeries_is404Problem()
    {
        SeriesIsMissing();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/series/99/book-candidates?q=a"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _dispatcher.DidNotReceive().Query(Arg.Any<SearchBooksForSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddBook_dispatchesTheCommandAndReturnsTheRowWithItsOrder()
    {
        SeriesExists();
        _dispatcher.Query(Arg.Any<GetSeriesBookRow>(), Arg.Any<CancellationToken>())
            .Returns(new SeriesBookRow(12, "Second Foundation", "Isaac Asimov", 3, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series/4/books/12"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(12, json.GetProperty("id").GetInt32());
        Assert.Equal(3, json.GetProperty("seriesOrder").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddBookToSeries>(c => c.SeriesId == 4 && c.BookId == 12), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddBook_ofAMissingBook_is404AndAddsNothing()
    {
        SeriesExists();
        _dispatcher.Query(Arg.Any<GetSeriesBookRow>(), Arg.Any<CancellationToken>()).Returns((SeriesBookRow?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series/4/books/99"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddBookToSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddBook_toAMissingSeries_is404AndAddsNothing()
    {
        SeriesIsMissing();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/series/99/books/12"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddBookToSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveBook_dispatchesTheCommandAndReturns204()
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/series/4/books/9"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<RemoveBookFromSeries>(c => c.BookId == 9), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveBook_notInThisSeries_is204AndLeavesItsOwnSeriesAlone()
    {
        SeriesExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/series/4/books/9"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveBookFromSeries>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveBook_ofAMissingSeries_is404Problem()
    {
        SeriesIsMissing();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/series/99/books/9"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("4", 4, null, "4")]
    [InlineData(" 4.5 ", 4, "4.5", "4.5")]
    [InlineData("1A", 1, "1A", "1A")]
    public async Task SetOrder_parsesTheTextAndReturnsTheOrderAndDisplay(
        string text, int order, string? storedDisplay, string display)
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order",
            new { order = text }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(order, json.GetProperty("order").GetInt32());
        Assert.Equal(display, json.GetProperty("display").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookSeriesOrder>(c => c.BookId == 9 && c.Order == order && c.OrderDisplay == storedDisplay),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    public async Task SetOrder_withAnUnparseableOrder_is400Problem(string text)
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order",
            new { order = text }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookSeriesOrder>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetOrder_withALabelOnly_keepsTheLabelWithNoSortKey()
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order",
            new { order = "II" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("order").ValueKind);
        Assert.Equal("II", json.GetProperty("display").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookSeriesOrder>(c => c.BookId == 9 && c.Order == null && c.OrderDisplay == "II"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task SetOrder_withABlankOrder_clearsIt(string text)
    {
        SeriesExists(new SeriesBookRow(9, "Foundation", "Isaac Asimov", 1, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order",
            new { order = text }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("order").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("display").ValueKind);
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookSeriesOrder>(c => c.BookId == 9 && c.Order == null && c.OrderDisplay == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetOrder_withoutAnOrder_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order", new { }));

        await AssertBadRequestProblemAsync(response);
    }

    [Fact]
    public async Task SetOrder_forABookNotInTheSeries_is404Problem()
    {
        SeriesExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/series/4/books/9/order",
            new { order = "2" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookSeriesOrder>(), Arg.Any<CancellationToken>());
    }
}
