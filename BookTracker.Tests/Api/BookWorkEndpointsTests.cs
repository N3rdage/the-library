using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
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

// The remove-work and reorder-works endpoints behind a TestServer, with the
// commands captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class BookWorkEndpointsTests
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

    private static WorkDetail Work(int id) =>
        new(id, $"Work {id}", null, "Author", 1, "", []);

    private void BookWithWorks(params int[] workIds) =>
        _dispatcher.Query(new GetBookDetail(7), Arg.Any<CancellationToken>()).Returns(new BookDetail(
            7, "Book", BookCategory.Fiction, BookStatus.Unread, 0, null, null, DateTime.UtcNow,
            workIds.Select(Work).ToList(), [], [], null));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadAsync(response);
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        return problem;
    }

    [Fact]
    public async Task Remove_dispatchesTheCommandAndAnswersTheTitle()
    {
        BookWithWorks(3, 4);
        _dispatcher.Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>()).Returns("Work 4");
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Work 4", (await ReadAsync(response)).GetProperty("title").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<RemoveWorkFromBook>(c => c.BookId == 7 && c.WorkId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheBookIsGone_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheWorkIsNotOnTheBook_is404Problem()
    {
        BookWithWorks(3, 4);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/9"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheCommandFindsNothing_is404Problem()
    {
        BookWithWorks(3, 4);
        _dispatcher.Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Remove_theOnlyWork_is409Problem()
    {
        BookWithWorks(3);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/3"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_dispatchesTheFullOrder()
    {
        _dispatcher.Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>()).Returns(true);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { workIds = new[] { 4, 3, 5 } }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<ReorderWorks>(c => c.BookId == 7 && c.OrderedWorkIds.SequenceEqual(new[] { 4, 3, 5 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_whenTheBookIsGone_is404Problem()
    {
        _dispatcher.Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>()).Returns(false);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { workIds = new[] { 4, 3 } }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Reorder_withoutWorkIds_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Attach_dispatchesTheCommandAndAnswersTheTitle()
    {
        _dispatcher.Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>()).Returns("Mort");
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Post, "/api/books/7/works/attach", new { workId = 3 }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Mort", (await ReadAsync(response)).GetProperty("title").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AttachWorkToBook>(c => c.BookId == 7 && c.WorkId == 3), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Attach_whenTheCommandFindsNothing_is404ProblemSayingWhy()
    {
        _dispatcher.Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Post, "/api/books/7/works/attach", new { workId = 3 }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Contains("already on this book", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Attach_withoutAWorkId_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Post, "/api/books/7/works/attach", new { }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>());
    }

    private void BookExists() => BookWithWorks(3);

    [Fact]
    public async Task Create_dispatchesTheCommandWithTheParsedDateAnd201()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>()).Returns((int?)42);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works", new
        {
            title = "Eric",
            subtitle = "A tale",
            authors = new[] { "Terry Pratchett", " " },
            contributors = new[] { new { name = "Josh Kirby", role = "Illustrator" } },
            firstPublished = "Oct 1990",
            genreIds = new[] { 2 },
        }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(42, (await ReadAsync(response)).GetProperty("workId").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateWorkOnBook>(c => c.BookId == 7
                && c.Title == "Eric"
                && c.Subtitle == "A tale"
                && c.AuthorNames.SequenceEqual(new[] { "Terry Pratchett" })
                && c.Contributors.Count == 1 && c.Contributors[0].Role == AuthorRole.Illustrator
                && c.FirstPublished == new DateOnly(1990, 10, 1)
                && c.Precision == DatePrecision.Month
                && c.GenreIds.SequenceEqual(new[] { 2 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withOnlyAContributorAndNoDate_isAccepted()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>()).Returns((int?)5);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works", new
        {
            title = "Dictionary",
            contributors = new[] { new { name = "An Editor", role = "Editor" } },
        }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateWorkOnBook>(c => c.FirstPublished == null && c.AuthorNames.Count == 0),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("", "Someone", "1990", "title")]
    [InlineData("  ", "Someone", "1990", "title")]
    [InlineData("Eric", " ", "1990", "authors")]
    [InlineData("Eric", "Someone", "last Tuesday", "firstPublished")]
    public async Task Create_invalidInput_is400OnTheField(string title, string author, string date, string field)
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works", new
        {
            title,
            authors = new[] { author },
            firstPublished = date,
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty(field).GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withAnAuthorRoleContributor_is400()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works", new
        {
            title = "Eric",
            contributors = new[] { new { name = "Someone", role = "Author" } },
        }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_whenTheBookIsGone_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works", new
        {
            title = "Eric",
            authors = new[] { "Terry Pratchett" },
        }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Post, "/api/books/7/works");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reorder_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Put, "/api/books/7/works/order");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_dispatchesNewAndExistingRowsInOrder()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>()).Returns(2);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new object[]
            {
                new { title = "Eric", authors = new[] { "Terry Pratchett", " " }, firstPublished = "Oct 1990", genreIds = new[] { 2 } },
                new { attachedWorkId = 9 },
                new { title = " " },
            },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await ReadAsync(response)).GetProperty("added").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<AttachWorksToBook>(c => c.BookId == 7
                && c.Rows.Count == 2
                && c.Rows[0].Title == "Eric"
                && c.Rows[0].AttachedWorkId == null
                && c.Rows[0].Authors.SequenceEqual(new[] { "Terry Pratchett" })
                && c.Rows[0].FirstPublished == new DateOnly(1990, 10, 1)
                && c.Rows[0].Precision == DatePrecision.Month
                && c.Rows[0].GenreIds.SequenceEqual(new[] { 2 })
                && c.Rows[1].AttachedWorkId == 9
                && !c.SingleAuthor && !c.SingleGenre),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_withSharedAuthorsAndGenres_passesThemAndNeedsNoRowCredit()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>()).Returns(2);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            singleAuthor = true,
            singleGenre = true,
            sharedAuthors = new[] { "Terry Pratchett" },
            sharedGenreIds = new[] { 3, 4 },
            rows = new[] { new { title = "One" }, new { title = "Two" } },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AttachWorksToBook>(c => c.SingleAuthor && c.SingleGenre
                && c.SharedAuthors.SequenceEqual(new[] { "Terry Pratchett" })
                && c.SharedGenreIds.SequenceEqual(new[] { 3, 4 })
                && c.Rows.Count == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_whenEveryRowIsAlreadyOnTheBook_answersAddedZero()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>()).Returns(0);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new[] { new { attachedWorkId = 3 } },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await ReadAsync(response)).GetProperty("added").GetInt32());
    }

    [Fact]
    public async Task Batch_withNoUsableRows_is400OnRows()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new[] { new { title = " " } },
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("rows").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_withANewRowAndNoCredit_is400NamingTheRow()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new object[]
            {
                new { title = "Fine", authors = new[] { "Someone" } },
                new { title = "Orphan" },
            },
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("rows[1].authors").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_withAnUnreadableDate_is400NamingTheRow()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new object[]
            {
                new { title = "Fine", authors = new[] { "Someone" } },
                new { title = "Odd", authors = new[] { "Someone" }, firstPublished = "last Tuesday" },
            },
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("rows[1].firstPublished").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_whenTheBookIsGone_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/batch", new
        {
            rows = new[] { new { attachedWorkId = 3 } },
        }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorksToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ParseContents_dropsMarkersAndPageNumbersAndSplitsTheAuthor()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/contents/parse", new
        {
            text = "1. Mort / Terry Pratchett\n- Eric ..... 45\n\nFahrenheit 451",
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lines = (await ReadAsync(response)).GetProperty("lines");
        Assert.Equal(3, lines.GetArrayLength());
        Assert.Equal("Mort", lines[0].GetProperty("title").GetString());
        Assert.Equal("Terry Pratchett", lines[0].GetProperty("author").GetString());
        Assert.Equal("Eric", lines[1].GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, lines[1].GetProperty("author").ValueKind);
        Assert.Equal("Fahrenheit 451", lines[2].GetProperty("title").GetString());
    }

    [Fact]
    public async Task ParseContents_withNoText_answersNoLines()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/contents/parse", new { }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await ReadAsync(response)).GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task ParseContents_overTheLineLimit_is400OnText()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/contents/parse", new
        {
            text = string.Join('\n', Enumerable.Repeat("Mort", ContentsParser.MaxLines + 1)),
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("text").GetArrayLength());
    }

    [Fact]
    public async Task Contents_overTheLineLimit_is400OnLines()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = "A",
            lines = Enumerable.Range(0, ContentsParser.MaxLines + 1).Select(i => new { title = $"T{i}" }).ToArray(),
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("lines").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ParseContents_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Post, "/api/books/contents/parse");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Contents_dispatchesTheLinesAndAnswersAddedAndSkipped()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>())
            .Returns(new ContentsSaveResult(2, 1));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = " Terry Pratchett ",
            lines = new object[]
            {
                new { title = " Eric ", author = (string?)null },
                new { title = "Work 3" },
                new { title = " " },
                new { title = "Sourcery", author = "Someone Else" },
            },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(2, body.GetProperty("added").GetInt32());
        Assert.Equal(1, body.GetProperty("skipped").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddContentsToBook>(c => c.BookId == 7
                && c.DefaultAuthor == "Terry Pratchett"
                && c.Lines.Count == 3
                && c.Lines[0].Title == "Eric" && c.Lines[0].Author == null
                && c.Lines[2].Author == "Someone Else"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Contents_aLineAlreadyOnTheBookNeedsNoAuthor()
    {
        BookExists();
        _dispatcher.Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>())
            .Returns(new ContentsSaveResult(1, 1));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            lines = new object[] { new { title = "work 3" }, new { title = "Eric", author = "Someone" } },
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Contents_whenTheBookIsGone_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = "A",
            lines = new[] { new { title = "Eric" } },
        }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Contents_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Post, "/api/books/7/works/contents");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Contents_withNoTitledLine_is400OnLines()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = "A",
            lines = new[] { new { title = " " } },
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("lines").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Contents_withATitleOrAuthorTooLong_is400NamingTheLine()
    {
        BookExists();
        await using var app = await StartAsync();

        var longTitle = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = "A",
            lines = new object[] { new { title = "Fine" }, new { title = new string('x', 301) } },
        }));
        var titleProblem = await AssertProblemAsync(longTitle, HttpStatusCode.BadRequest);
        Assert.Equal(1, titleProblem.GetProperty("errors").GetProperty("lines[1].title").GetArrayLength());

        var longAuthor = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            lines = new[] { new { title = "Fine", author = new string('x', 201) } },
        }));
        var authorProblem = await AssertProblemAsync(longAuthor, HttpStatusCode.BadRequest);
        Assert.Equal(1, authorProblem.GetProperty("errors").GetProperty("lines[0].author").GetArrayLength());

        var longDefault = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            defaultAuthor = new string('x', 201),
            lines = new[] { new { title = "Fine" } },
        }));
        var defaultProblem = await AssertProblemAsync(longDefault, HttpStatusCode.BadRequest);
        Assert.Equal(1, defaultProblem.GetProperty("errors").GetProperty("defaultAuthor").GetArrayLength());

        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Contents_aNewLineWithNoAuthorAndNoDefault_is400NamingTheLine()
    {
        BookExists();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/7/works/contents", new
        {
            lines = new object[]
            {
                new { title = "Fine", author = "Someone" },
                new { title = " " },
                new { title = "Orphan" },
            },
        }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(1, problem.GetProperty("errors").GetProperty("lines[2].author").GetArrayLength());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Post, "/api/books/7/works/batch");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
