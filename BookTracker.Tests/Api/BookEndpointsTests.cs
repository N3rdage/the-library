using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Formatting;
using BookTracker.Application.Wishlist;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using BookTracker.Web.Validation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The Add page's save and add-copy endpoints behind a TestServer, with the
// commands captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class BookEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private CreateBook? _created;

    public BookEndpointsTests()
    {
        _dispatcher.Send(Arg.Do<CreateBook>(c => _created = c), Arg.Any<CancellationToken>()).Returns(42);
        _dispatcher.Send(Arg.Any<ResolveWishlistHit>(), Arg.Any<CancellationToken>())
            .Returns(WishlistHitResult.NoMatch);
    }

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

    private static HttpRequestMessage Post(string path, object? body, bool xhr = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (xhr) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    // A left-out synopsisSource is omitted rather than sent as null, which the
    // non-nullable enum refuses.
    private static Dictionary<string, object?> WorkBody(string? workTitle, string? synopsis, string? synopsisSource)
    {
        var work = new Dictionary<string, object?>
        {
            ["title"] = workTitle,
            ["firstPublished"] = "1987",
            ["authors"] = new[] { "Terry Pratchett" },
            ["contributors"] = new[] { new { name = "Paul Kidby", role = "Illustrator" } },
            ["genreIds"] = new[] { 4 },
            ["synopsis"] = synopsis,
        };
        if (synopsisSource is not null) work["synopsisSource"] = synopsisSource;
        return work;
    }

    private static object SingleWorkBody(
        string? bookTitle = "Mort",
        string? workTitle = null,
        object? series = null,
        string? synopsis = null,
        string? synopsisSource = null,
        string? coverUrl = null,
        string? datePrinted = "Oct 1987",
        string[]? tags = null) => new
        {
            title = bookTitle,
            category = "Fiction",
            status = "Unread",
            rating = 3,
            notes = "n",
            work = WorkBody(workTitle, synopsis, synopsisSource),
            edition = new { isbn = "9780552131063", format = "MassMarketPaperback", datePrinted, publisher = "Corgi", coverUrl },
            copyCondition = "Good",
            series,
            tags,
        };

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task SingleWorkSave_mapsTheFormOntoCreateBook()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(
            series: new { seriesId = 7, name = (string?)null, orderLabel = "4" })));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal(42, (await ReadAsync(response)).GetProperty("bookId").GetInt32());
        var command = Assert.IsType<CreateBook>(_created);
        Assert.Equal(new NewBook("Mort", BookCategory.Fiction, BookStatus.Unread, 3, "n", null), command.Book);
        var work = Assert.IsType<SingleWork>(command.Works);
        Assert.Equal("Mort", work.Title);
        Assert.Equal(new DateOnly(1987, 1, 1), work.FirstPublished);
        Assert.Equal(DatePrecision.Year, work.Precision);
        Assert.Equal(["Terry Pratchett"], work.Authors);
        Assert.Equal([new ContributorInput("Paul Kidby", AuthorRole.Illustrator)], work.Contributors);
        Assert.Equal([4], work.GenreIds);
        Assert.Equal(SynopsisSource.None, work.SynopsisSource);
        Assert.Null(work.Synopsis);
        Assert.Equal("9780552131063", command.Edition.Isbn);
        Assert.Equal(BookFormat.MassMarketPaperback, command.Edition.Format);
        Assert.Equal(new DateOnly(1987, 10, 1), command.Edition.DatePrinted);
        Assert.Equal(DatePrecision.Month, command.Edition.DatePrintedPrecision);
        Assert.Equal("Corgi", command.Edition.PublisherName);
        Assert.Equal(BookCondition.Good, command.CopyCondition);
        Assert.Equal(new SeriesChoice(7, null, "4"), command.Series);
        Assert.Empty(command.TagNames);
    }

    [Fact]
    public async Task WorkTitle_winsOverTheBookTitle_whenSet()
    {
        await using var app = await StartAsync();

        await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(workTitle: "Mort: the Novel")));

        Assert.Equal("Mort: the Novel", Assert.IsType<SingleWork>(_created!.Works).Title);
    }

    [Theory]
    [InlineData(null, "OpenLibrary", "None")]
    [InlineData("A tale.", null, "Manual")]
    [InlineData("A tale.", "None", "Manual")]
    [InlineData("A tale.", "OpenLibrary", "OpenLibrary")]
    public async Task Synopsis_blankIsNone_otherwiseTheClientsSourceOrManual(string? synopsis, string? source, string expected)
    {
        await using var app = await StartAsync();

        await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(synopsis: synopsis, synopsisSource: source)));

        var work = Assert.IsType<SingleWork>(_created!.Works);
        Assert.Equal(Enum.Parse<SynopsisSource>(expected), work.SynopsisSource);
        Assert.Equal(synopsis, work.Synopsis);
    }

    [Fact]
    public async Task CollectionSave_mapsEachRow()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "Short Stories",
            category = "Fiction",
            status = "Unread",
            rating = 0,
            collection = new
            {
                rows = new object[]
                {
                    new { attachedWorkId = 9 },
                    new { title = "Tale", firstPublished = "1990-05-02", authors = new[] { "A" }, genreIds = new[] { 2 } },
                },
                singleAuthor = true,
                singleGenre = false,
                sharedAuthors = new[] { "Shared" },
                sharedGenreIds = new[] { 5 },
            },
            edition = new { format = "Hardcover" },
            copyCondition = "Fine",
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var collection = Assert.IsType<WorkCollection>(_created!.Works);
        Assert.Equal(2, collection.Rows.Count);
        Assert.Equal(9, collection.Rows[0].AttachedWorkId);
        Assert.Equal("Tale", collection.Rows[1].Title);
        Assert.Equal(new DateOnly(1990, 5, 2), collection.Rows[1].FirstPublished);
        Assert.Equal(DatePrecision.Day, collection.Rows[1].Precision);
        Assert.Equal([2], collection.Rows[1].GenreIds);
        Assert.True(collection.SingleAuthor);
        Assert.False(collection.SingleGenre);
        Assert.Equal(["Shared"], collection.SharedAuthors);
        Assert.Equal([5], collection.SharedGenreIds);
        Assert.Equal(new SeriesChoice(null, null, null), _created.Series);
    }

    [Fact]
    public async Task BothWorkAndCollection_is400()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "T",
            work = new { authors = new[] { "A" } },
            collection = new { rows = Array.Empty<object>() },
            edition = new { format = "Hardcover" },
            copyCondition = "Good",
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NeitherWorkNorCollection_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books", new { title = "T", edition = new { format = "Hardcover" }, copyCondition = "Good" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MissingBody_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BadEditionCoverUrl_is400WithTheSharedMessage()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books", SingleWorkBody(coverUrl: "http://10.0.0.1/c.jpg")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await ReadAsync(response)).GetProperty("errors").GetProperty("edition.coverUrl");
        Assert.Equal(CoverUrlAttribute.Message, errors[0].GetString());
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BadBookCoverUrl_is400()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "T",
            defaultCoverArtUrl = "ftp://example.com/c.jpg",
            work = new { authors = new[] { "A" } },
            edition = new { format = "Hardcover" },
            copyCondition = "Good",
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OverLongTitle_is400NamingTheField()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books", SingleWorkBody(bookTitle: new string('t', Book.TitleMaxLength + 1))));

        await AssertTooLongAsync(response, "title");
    }

    [Fact]
    public async Task OverLongPublisher_is400NamingTheField()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "T",
            work = new { authors = new[] { "A" } },
            edition = new { format = "Hardcover", publisher = new string('p', Publisher.NameMaxLength + 1) },
            copyCondition = "Good",
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        await AssertTooLongAsync(response, "edition.publisher");
    }

    [Fact]
    public async Task OverLongCoverUrl_is400NamingTheField()
    {
        await using var app = await StartAsync();
        var url = "https://example.com/" + new string('c', Book.CoverUrlMaxLength);

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(coverUrl: url)));

        await AssertTooLongAsync(response, "edition.coverUrl");
    }

    [Fact]
    public async Task OverLongTagName_is400NamingTheField()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books/3/tags", new { name = new string('g', Tag.NameMaxLength + 1) }));

        await AssertTooLongAsync(response, "name");
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddTagToBook>(), Arg.Any<CancellationToken>());
    }

    private static async Task AssertTooLongAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.StartsWith("Use at most", (await ReadAsync(response)).GetProperty("errors").GetProperty(field)[0].GetString());
    }

    [Fact]
    public async Task UnreadableDate_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books", SingleWorkBody(datePrinted: "sometime")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DomainRuleException_is409()
    {
        _dispatcher.Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new DomainRuleException("Title is required.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // An already-owned ISBN reaches the handler's DomainRuleException; the page
    // reads its detail and then looks the ISBN up for the existing book.
    [Fact]
    public async Task AnAlreadyOwnedIsbn_is409WithTheMessageAsDetail()
    {
        _dispatcher.Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(
                new DomainRuleException("“Mort” with ISBN 9780552131063 is already in the library.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "“Mort” with ISBN 9780552131063 is already in the library.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ResolvedWishlistItem_isReportedWithTheAddPagesWording()
    {
        _dispatcher.Send(Arg.Any<ResolveWishlistHit>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistHitResult(WishlistHitOutcome.Resolved, "Mort", 1));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(
            "Removed \"Mort\" from your wishlist: you now own it.",
            (await ReadAsync(response)).GetProperty("wishlistMessage").GetString());
        await _dispatcher.Received().Send(
            Arg.Is<ResolveWishlistHit>(c => c.Isbn == "9780552131063"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AmbiguousWishlistMatch_isReported()
    {
        _dispatcher.Send(Arg.Any<ResolveWishlistHit>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistHitResult(WishlistHitOutcome.Ambiguous, null, 2));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(
            "This ISBN matches 2 wishlist items, so none was removed. Check your wishlist.",
            (await ReadAsync(response)).GetProperty("wishlistMessage").GetString());
    }

    [Fact]
    public async Task NoWishlistMatch_hasNoMessage()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(JsonValueKind.Null, (await ReadAsync(response)).GetProperty("wishlistMessage").ValueKind);
    }

    [Fact]
    public async Task WishlistFailure_neverFailsTheSave()
    {
        _dispatcher.Send(Arg.Any<ResolveWishlistHit>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<WishlistHitResult>(new InvalidOperationException("db down")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(42, body.GetProperty("bookId").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("wishlistMessage").ValueKind);
    }

    [Fact]
    public async Task AddCopy_dispatchesAndReturnsTheCopyId()
    {
        _dispatcher.Send(Arg.Any<AddCopyToEdition>(), Arg.Any<CancellationToken>()).Returns(11);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/editions/5/copies", new { condition = "Fine", label = "Signed" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(11, (await ReadAsync(response)).GetProperty("copyId").GetInt32());
        await _dispatcher.Received().Send(
            Arg.Is<AddCopyToEdition>(c => c.EditionId == 5 && c.Condition == BookCondition.Fine && c.Label == "Signed"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_withTags_passesThemTrimmedAndDistinctToCreateBook()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(
            tags: [" Signed ", "", "   ", "signed", "First edition"])));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(["Signed", "First edition"], Assert.IsType<CreateBook>(_created).TagNames);
    }

    [Fact]
    public async Task Save_withoutTags_passesNone()
    {
        await using var app = await StartAsync();

        await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody()));

        Assert.Empty(Assert.IsType<CreateBook>(_created).TagNames);
    }

    [Fact]
    public async Task Save_withATooLongTag_is400OnThatTag()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books", SingleWorkBody(
            tags: ["ok", new string('x', Tag.NameMaxLength + 1)])));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("tags[1]", out _));
        Assert.Null(_created);
    }

    [Fact]
    public async Task AddScannedCopy_dispatchesTheTrimmedIsbnAndTags()
    {
        _dispatcher.Send(Arg.Any<AddScannedCopy>(), Arg.Any<CancellationToken>()).Returns((int?)11);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books/scanned-copies", new { isbn = " 9780552131063 ", tags = new[] { "Signed", "signed", " " } }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(11, (await ReadAsync(response)).GetProperty("copyId").GetInt32());
        await _dispatcher.Received().Send(
            Arg.Is<AddScannedCopy>(c => c.Isbn == "9780552131063" && c.TagNames.SequenceEqual(new[] { "Signed" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddScannedCopy_forAnUnknownIsbn_is404()
    {
        _dispatcher.Send(Arg.Any<AddScannedCopy>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books/scanned-copies", new { isbn = "9780552131063" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddScannedCopy_withABlankIsbn_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/books/scanned-copies", new { isbn = "  " }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddScannedCopy>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddScannedCopy_withATooLongTag_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/scanned-copies",
            new { isbn = "9780552131063", tags = new[] { new string('x', Tag.NameMaxLength + 1) } }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddScannedCopy>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddCopy_toAMissingEdition_is404()
    {
        _dispatcher.Send(Arg.Any<AddCopyToEdition>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new NotFoundException("Edition 5 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/editions/5/copies", new { condition = "Fine" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddCopy_hasNoLocationHeader()
    {
        _dispatcher.Send(Arg.Any<AddCopyToEdition>(), Arg.Any<CancellationToken>()).Returns(11);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/editions/5/copies", new { condition = "Fine" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    // Edition.AddCopy refuses a label over Copy.LabelMaxLength with a
    // DomainRuleException, which the api group maps to 409.
    [Fact]
    public async Task AddCopy_withATooLongLabel_is409()
    {
        _dispatcher.Send(Arg.Any<AddCopyToEdition>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(
                new DomainRuleException($"The label must be at most {Copy.LabelMaxLength} characters.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/editions/5/copies", new { condition = "Fine", label = new string('x', Copy.LabelMaxLength + 1) }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            $"The label must be at most {Copy.LabelMaxLength} characters.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AddCopy_withoutACondition_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/editions/5/copies", new { label = "Signed" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddCopyToEdition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_withoutAnEditionFormat_is400Problem()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "T",
            work = new { authors = new[] { "A" } },
            edition = new { isbn = "9780552131063" },
            copyCondition = "Good",
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_withoutACopyCondition_is400Problem()
    {
        await using var app = await StartAsync();
        var body = new
        {
            title = "T",
            work = new { authors = new[] { "A" } },
            edition = new { format = "Hardcover" },
        };

        var response = await app.GetTestClient().SendAsync(Post("/api/books", body));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateBook>(), Arg.Any<CancellationToken>());
    }

    private static async Task AssertBadRequestProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(400, (await ReadAsync(response)).GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("/api/books")]
    [InlineData("/api/editions/5/copies")]
    public async Task WriteWithoutXRequestedWith_is403(string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post(path, new { }, xhr: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/books")]
    [InlineData("/api/editions/5/copies")]
    public async Task CrossSiteWrite_is403(string path)
    {
        await using var app = await StartAsync();
        var request = Post(path, new { });
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static BookDetail SampleDetail() => new(
        Id: 9,
        Title: "Mort",
        Category: BookCategory.Fiction,
        Status: BookStatus.Read,
        Rating: 4,
        Notes: "Lent twice.",
        CoverUrl: "https://covers.example/mort.jpg",
        DateAdded: new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
        Works: [new WorkDetail(3, "Mort", "A Discworld Novel", "Terry Pratchett", 5, "1987", ["Fantasy"],
            new SynopsisDetail("Death takes an apprentice.", SynopsisSource.OpenLibrary))],
        Editions:
        [
            new EditionDetail(11, "9780552131063", BookFormat.MassMarketPaperback, "Mass market paperback", "Corgi",
                "Oct 1987", "https://covers.example/e11.jpg", false,
                [
                    new CopyDetail(21, BookCondition.Good, new DateTime(2026, 2, 3), "Signed", Label: "Blue"),
                    new CopyDetail(22, BookCondition.VeryGood, null, null,
                        new CopyLoanDetail(31, "Ada", new DateOnly(2026, 3, 1), new DateOnly(2026, 4, 1))),
                    new CopyDetail(23, BookCondition.Fair, null, null, null,
                        CopyDisposition.Donated, new DateOnly(2026, 5, 6), "Given to the school fair"),
                ],
                EditionNumber: 2),
        ],
        Tags: [new TagDetail(1, "discworld")],
        Series: new SeriesInfo(4, "Discworld", SeriesType.Series, "4"),
        Synopsis: new SynopsisDetail("Book-level words.", SynopsisSource.Manual));

    [Fact]
    public async Task GetBook_returnsTheBookDetail()
    {
        _dispatcher.Query(Arg.Is<GetBookDetail>(q => q.BookId == 9), Arg.Any<CancellationToken>()).Returns(SampleDetail());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/books/9");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Mort", body.GetProperty("title").GetString());
        Assert.Equal("Read", body.GetProperty("status").GetString());
        Assert.Equal("Discworld", body.GetProperty("series").GetProperty("name").GetString());
        Assert.Equal("4", body.GetProperty("series").GetProperty("orderLabel").GetString());
        Assert.Equal("OpenLibrary", body.GetProperty("works")[0].GetProperty("synopsis").GetProperty("source").GetString());
        Assert.Equal(5, body.GetProperty("works")[0].GetProperty("leadAuthorId").GetInt32());
        Assert.Equal("discworld", body.GetProperty("tags")[0].GetProperty("name").GetString());
        var copies = body.GetProperty("editions")[0].GetProperty("copies");
        Assert.Equal(3, copies.GetArrayLength());
        Assert.Equal("Blue", copies[0].GetProperty("label").GetString());
        Assert.Equal("Ada", copies[1].GetProperty("openLoan").GetProperty("borrowerName").GetString());
        Assert.Equal("2026-04-01", copies[1].GetProperty("openLoan").GetProperty("dueOn").GetString());
        Assert.Equal("Donated", copies[2].GetProperty("disposition").GetString());
        Assert.Equal("2026-05-06", copies[2].GetProperty("removedOn").GetString());
    }

    // The query answers null for a missing book and for a soft-deleted one.
    [Fact]
    public async Task GetBook_missingOrSoftDeleted_is404Problem()
    {
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns((BookDetail?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/books/404");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(404, (await ReadAsync(response)).GetProperty("status").GetInt32());
    }

    private static HttpRequestMessage Send(HttpMethod method, string path, object? body = null, bool xhr = true)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (xhr) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    [Fact]
    public async Task SetRating_dispatchesRateBook()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/rating", new { rating = 5 }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RateBook>(c => c.BookId == 9 && c.Rating == 5), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(6)]
    [InlineData(-1)]
    public async Task SetRating_outOfRange_is400AndDispatchesNothing(int rating)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/rating", new { rating }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RateBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetRating_withoutARating_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/rating", new { }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SetRating_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<RateBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/rating", new { rating = 3 }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetStatus_dispatchesSetBookStatus()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/status", new { status = "Reading" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookStatus>(c => c.BookId == 9 && c.Status == BookStatus.Reading), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"status\":\"Nonsense\"}")]
    [InlineData("{\"status\":99}")]
    public async Task SetStatus_badStatus_is400(string json)
    {
        await using var app = await StartAsync();
        var request = Send(HttpMethod.Put, "/api/books/9/status");
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookStatus>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetStatus_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<SetBookStatus>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/status", new { status = "Read" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetCollectionState_dispatchesSetBookCollectionState()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/9/collection-state", new { state = "NotACollection" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookCollectionState>(c => c.BookId == 9 && c.State == BookCollectionState.NotACollection),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"state\":\"Nonsense\"}")]
    [InlineData("{\"state\":\"Suspected\"}")]
    [InlineData("{\"state\":\"NothingSaid\"}")]
    [InlineData("{\"state\":99}")]
    public async Task SetCollectionState_notAChoice_is400(string json)
    {
        await using var app = await StartAsync();
        var request = Send(HttpMethod.Put, "/api/books/9/collection-state");
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookCollectionState>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetCollectionState_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<SetBookCollectionState>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/9/collection-state", new { state = "Verified" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task MarkRead_dispatchesMarkBookRead()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/mark-read", new { rating = 4, notes = "Loved it" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<MarkBookRead>(c => c.BookId == 9 && c.Rating == 4 && c.Notes == "Loved it"), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public async Task MarkRead_outOfRange_is400AndDispatchesNothing(int rating)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/mark-read", new { rating }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MarkBookRead>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MarkRead_withoutARating_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/mark-read", new { notes = "n" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MarkRead_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<MarkBookRead>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/mark-read", new { rating = 3 }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SetNotes_dispatchesUpdateBookNotes()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/notes", new { notes = "Lent twice." }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateBookNotes>(c => c.BookId == 9 && c.Notes == "Lent twice."), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetNotes_withNullNotes_clearsThem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/notes", new { notes = (string?)null }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateBookNotes>(c => c.BookId == 9 && c.Notes == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetNotes_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<UpdateBookNotes>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9/notes", new { notes = "x" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddTag_returnsTheResolvedTag()
    {
        _dispatcher.Send(Arg.Any<AddTagToBook>(), Arg.Any<CancellationToken>()).Returns(new TagDetail(7, "discworld"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/9/tags", new { name = "Discworld" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(7, body.GetProperty("id").GetInt32());
        Assert.Equal("discworld", body.GetProperty("name").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddTagToBook>(c => c.BookId == 9 && c.TagName == "Discworld"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddTag_blankName_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/9/tags", new { name = "  " }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddTagToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddTag_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<AddTagToBook>(), Arg.Any<CancellationToken>()).Returns((TagDetail?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/9/tags", new { name = "x" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task RemoveTag_dispatchesAndIs204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/9/tags/7"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RemoveTagFromBook>(c => c.BookId == 9 && c.TagId == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TagSuggestions_returnTheNames()
    {
        _dispatcher.Query(Arg.Is<GetTagSuggestions>(q => q.Query == "disc"), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>)["discworld", "disco"]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/tags/suggestions?q=disc");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(2, body.GetArrayLength());
        Assert.Equal("discworld", body[0].GetString());
    }

    private static readonly BookEditForm StoredForm =
        new(9, "Mort", BookCategory.Fiction, "https://covers.example/mort.jpg", 4, 4, null, "Words.");

    [Fact]
    public async Task EditForm_returnsTheFormWithTheOrderAsText()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm with { SeriesOrder = 4, SeriesOrderDisplay = "4A" });
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/books/9/edit-form");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Mort", body.GetProperty("title").GetString());
        Assert.Equal(4, body.GetProperty("seriesId").GetInt32());
        Assert.Equal("4A", body.GetProperty("seriesOrder").GetString());
    }

    [Fact]
    public async Task EditForm_withoutASeries_hasNoOrder()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm with { SeriesId = null });
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/books/9/edit-form"));

        Assert.Equal(JsonValueKind.Null, body.GetProperty("seriesOrder").ValueKind);
    }

    [Fact]
    public async Task EditForm_onAMissingBook_is404()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns((BookEditForm?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/books/9/edit-form");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static object UpdateBody(string? title = "Mort II", string? coverUrl = "https://covers.example/mort.jpg", int? seriesId = 4, string? order = "4.5") =>
        new { title, category = "NonFiction", coverUrl, seriesId, seriesOrder = order, synopsis = "New words." };

    [Fact]
    public async Task UpdateBook_dispatchesUpdateBookDetailsWithTheParsedOrder()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody()));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateBookDetails>(c => c.BookId == 9 && c.Title == "Mort II" && c.Category == BookCategory.NonFiction
                && c.CoverUrl == "https://covers.example/mort.jpg" && c.SeriesId == 4
                && c.SeriesOrder == 4 && c.SeriesOrderDisplay == "4.5" && c.Synopsis == "New words."),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateBook_withNoSeries_dropsTheOrder()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody(seriesId: null, order: "7")));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateBookDetails>(c => c.SeriesId == null && c.SeriesOrder == null && c.SeriesOrderDisplay == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateBook_keepsAnUnchangedStoredCoverUrlThatIsNotAcceptable()
    {
        const string stored = "http://127.0.0.1:10000/covers/a.jpg";
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm with { DefaultCoverArtUrl = stored });
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody(coverUrl: stored)));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task UpdateBook_withAnEditedUnacceptableCoverUrl_is400()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody(coverUrl: "http://127.0.0.1/x.jpg")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("coverUrl", out _));
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateBookDetails>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateBook_blankTitle_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody(title: "  ")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateBookDetails>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateBook_onAMissingBook_is404()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns((BookEditForm?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateBook_domainRefusal_is409WithTheMessage()
    {
        _dispatcher.Query(Arg.Any<GetBookEditForm>(), Arg.Any<CancellationToken>()).Returns(StoredForm);
        _dispatcher.Send(Arg.Any<UpdateBookDetails>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("Synopsis is too long.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/books/9", UpdateBody()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Synopsis is too long.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DeleteBook_dispatchesAndIs204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/9"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<DeleteBook>(c => c.BookId == 9), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteBook_whileACopyIsLent_is409WithTheMessage()
    {
        _dispatcher.Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("A copy is lent out.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/9"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("A copy is lent out.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task DeleteBook_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/9"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("PUT", "/api/books/9")]
    [InlineData("DELETE", "/api/books/9")]
    [InlineData("PUT", "/api/books/9/rating")]
    [InlineData("PUT", "/api/books/9/status")]
    [InlineData("PUT", "/api/books/9/notes")]
    [InlineData("POST", "/api/books/9/tags")]
    [InlineData("DELETE", "/api/books/9/tags/7")]
    [InlineData("PUT", "/api/works/3")]
    public async Task BookEditWithoutXRequestedWith_is403(string method, string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(new HttpMethod(method), path, new { }, xhr: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static object WorkBody(string? title = "Mort", string? firstPublished = "Oct 1973", object[]? contributors = null, string[]? authors = null) => new
    {
        title,
        subtitle = "A tale",
        authors = authors ?? ["Terry Pratchett"],
        contributors = contributors ?? [new { name = "Paul Kidby", role = "Illustrator" }, new { name = " ", role = "Editor" }],
        firstPublished,
        genreIds = new[] { 2, 5 },
        synopsis = "Death takes an apprentice.",
    };

    [Fact]
    public async Task WorkEditForm_returnsTheFormWithTheDateAsText()
    {
        _dispatcher.Query(Arg.Any<GetWorkForEdit>(), Arg.Any<CancellationToken>()).Returns(new WorkForEdit(
            3, "Mort", null, ["Terry Pratchett"], [new WorkContributorView("Paul Kidby", AuthorRole.Illustrator)],
            new DateOnly(1973, 10, 1), DatePrecision.Month, [2, 5], "Words."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/works/3/edit-form");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Mort", body.GetProperty("title").GetString());
        Assert.Equal("Terry Pratchett", body.GetProperty("authors")[0].GetString());
        Assert.Equal("Illustrator", body.GetProperty("contributors")[0].GetProperty("role").GetString());
        Assert.Equal(PartialDateParser.Format(new DateOnly(1973, 10, 1), DatePrecision.Month), body.GetProperty("firstPublished").GetString());
        Assert.Equal(5, body.GetProperty("genreIds")[1].GetInt32());
    }

    [Fact]
    public async Task WorkEditForm_onAMissingWork_is404()
    {
        _dispatcher.Query(Arg.Any<GetWorkForEdit>(), Arg.Any<CancellationToken>()).Returns((WorkForEdit?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/works/3/edit-form");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateWork_dispatchesUpdateWorkWithTheParsedDate()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3", WorkBody()));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateWork>(c => c.WorkId == 3 && c.Title == "Mort" && c.Subtitle == "A tale"
                && c.AuthorNames.SequenceEqual(new[] { "Terry Pratchett" })
                && c.Contributors.Count == 1 && c.Contributors[0].Name == "Paul Kidby" && c.Contributors[0].Role == AuthorRole.Illustrator
                && c.FirstPublished == new DateOnly(1973, 10, 1) && c.Precision == DatePrecision.Month
                && c.GenreIds.SequenceEqual(new[] { 2, 5 }) && c.Synopsis == "Death takes an apprentice."),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWork_withBlankDate_clearsIt()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3", WorkBody(firstPublished: "  ")));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateWork>(c => c.FirstPublished == null), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("  ", "1973")]
    [InlineData("Mort", "not a date")]
    public async Task UpdateWork_withBadTitleOrDate_is400(string title, string date)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3", WorkBody(title, date)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWork_withAnUnknownRole_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3",
            WorkBody(contributors: [new { name = "X", role = 99 }])));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWork_withAnAuthorRoleContributor_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3",
            WorkBody(contributors: [new { name = "X", role = "Author" }])));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateWork>(), Arg.Any<CancellationToken>());
    }

    private static object EditionBody(
        string? coverUrl = "https://covers.example.com/mort.jpg", string? datePrinted = "Oct 1987") => new
        {
            isbn = "9780552131063",
            format = "MassMarketPaperback",
            publisher = "Corgi",
            datePrinted,
            coverUrl,
            firstCopyCondition = "VeryGood",
        };

    private static object EditionUpdateBody(string? coverUrl = "https://covers.example.com/mort.jpg", string? datePrinted = "Oct 1987") => new
    {
        isbn = "9780552131063",
        format = "Hardcover",
        publisher = "Corgi",
        datePrinted,
        coverUrl,
    };

    [Fact]
    public async Task EditionEditForm_returnsTheFieldsWithTheDateAsText()
    {
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns(new EditionForEdit(
            5, 9, "9780552131063", BookFormat.Hardcover, "Corgi", new DateOnly(1987, 10, 1), DatePrecision.Month, "https://covers.example.com/mort.jpg"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/editions/5/edit-form");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(9, body.GetProperty("bookId").GetInt32());
        Assert.Equal("9780552131063", body.GetProperty("isbn").GetString());
        Assert.Equal("Hardcover", body.GetProperty("format").GetString());
        Assert.Equal("Corgi", body.GetProperty("publisher").GetString());
        Assert.Equal(PartialDateParser.Format(new DateOnly(1987, 10, 1), DatePrecision.Month), body.GetProperty("datePrinted").GetString());
        Assert.Equal("https://covers.example.com/mort.jpg", body.GetProperty("coverUrl").GetString());
    }

    [Fact]
    public async Task EditionEditForm_onAMissingEdition_is404()
    {
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns((EditionForEdit?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/editions/5/edit-form");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddEdition_dispatchesAddEditionToBookAndAnswers201WithTheId()
    {
        _dispatcher.Send(Arg.Any<AddEditionToBook>(), Arg.Any<CancellationToken>()).Returns(77);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/9/editions", EditionBody()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(77, (await ReadAsync(response)).GetProperty("editionId").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddEditionToBook>(c => c.BookId == 9 && c.Isbn == "9780552131063"
                && c.Format == BookFormat.MassMarketPaperback && c.PublisherName == "Corgi"
                && c.DatePrinted == new DateOnly(1987, 10, 1) && c.DatePrintedPrecision == DatePrecision.Month
                && c.CoverUrl == "https://covers.example.com/mort.jpg"
                && c.FirstCopyCondition == BookCondition.VeryGood),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddEdition_withABlankCoverAndDate_savesNeither()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/9/editions", EditionBody(coverUrl: "  ", datePrinted: "")));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddEditionToBook>(c => c.CoverUrl == null && c.DatePrinted == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddEdition_withAnUnacceptableCoverUrl_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/9/editions", EditionBody(coverUrl: "http://127.0.0.1/x.jpg")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddEditionToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddEdition_withAnUnreadableDate_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/9/editions", EditionBody(datePrinted: "not a date")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddEditionToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddEdition_onAMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<AddEditionToBook>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<int>(new NotFoundException("Book 9 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/9/editions", EditionBody()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateEdition_dispatchesUpdateEdition()
    {
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns(new EditionForEdit(
            5, 9, null, BookFormat.Hardcover, null, null, DatePrecision.Year, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/editions/5", EditionUpdateBody()));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateEdition>(c => c.EditionId == 5 && c.Isbn == "9780552131063"
                && c.Format == BookFormat.Hardcover && c.PublisherName == "Corgi"
                && c.DatePrinted == new DateOnly(1987, 10, 1) && c.DatePrintedPrecision == DatePrecision.Month
                && c.CoverUrl == "https://covers.example.com/mort.jpg"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateEdition_keepsAStoredCoverUrlTheRuleWouldRefuse_whileItIsUnchanged()
    {
        const string stored = "http://127.0.0.1:10000/devstoreaccount1/book-covers/5.jpg";
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns(new EditionForEdit(
            5, 9, null, BookFormat.Hardcover, null, null, DatePrecision.Year, stored));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/editions/5", EditionUpdateBody(coverUrl: stored)));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<UpdateEdition>(c => c.CoverUrl == stored), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateEdition_withAnEditedUnacceptableCoverUrl_is400()
    {
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns(new EditionForEdit(
            5, 9, null, BookFormat.Hardcover, null, null, DatePrecision.Year, "http://127.0.0.1/old.jpg"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/editions/5", EditionUpdateBody(coverUrl: "http://127.0.0.1/new.jpg")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateEdition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateEdition_withAnUnreadableDate_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/editions/5", EditionUpdateBody(datePrinted: "not a date")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateEdition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateEdition_onAMissingEdition_is404()
    {
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>()).Returns((EditionForEdit?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/editions/5", EditionUpdateBody()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateEdition>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CopyEditForm_returnsTheFieldsWithTheDateAsADay()
    {
        _dispatcher.Query(Arg.Any<GetCopyForEdit>(), Arg.Any<CancellationToken>()).Returns(new CopyForEdit(
            4, 5, BookCondition.Fine, new DateTime(2026, 3, 9), "Gift", Label: "Signed"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/copies/4/edit-form");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Fine", body.GetProperty("condition").GetString());
        Assert.Equal("2026-03-09", body.GetProperty("dateAcquired").GetString());
        Assert.Equal("Gift", body.GetProperty("notes").GetString());
        Assert.Equal("Signed", body.GetProperty("label").GetString());
    }

    [Fact]
    public async Task CopyEditForm_onAMissingCopy_is404()
    {
        _dispatcher.Query(Arg.Any<GetCopyForEdit>(), Arg.Any<CancellationToken>()).Returns((CopyForEdit?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/copies/4/edit-form");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateCopy_dispatchesUpdateCopy()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/copies/4",
            new { condition = "Fine", dateAcquired = "2026-03-09", notes = "Gift", label = "Signed" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UpdateCopy>(c => c.CopyId == 4 && c.Condition == BookCondition.Fine
                && c.DateAcquired == new DateTime(2026, 3, 9) && c.Notes == "Gift" && c.Label == "Signed"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateCopy_onAMissingCopy_is404()
    {
        _dispatcher.Send(Arg.Any<UpdateCopy>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Copy 4 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/copies/4", new { condition = "Fine" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateCopy_withATooLongLabel_is409()
    {
        _dispatcher.Send(Arg.Any<UpdateCopy>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(
                new DomainRuleException($"The label must be at most {Copy.LabelMaxLength} characters.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/copies/4",
            new { condition = "Fine", label = new string('x', Copy.LabelMaxLength + 1) }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task UpdateCopy_withoutACondition_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/copies/4", new { label = "Signed" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<UpdateCopy>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveCopy_dispatchesRemoveCopyFromCollection()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/copies/4/removal",
            new { reason = "Lost", removedOn = "2026-03-09", note = "Left on a train" }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RemoveCopyFromCollection>(c => c.CopyId == 4 && c.Reason == CopyDisposition.Lost
                && c.RemovedOn == new DateOnly(2026, 3, 9) && c.Note == "Left on a train"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Owned")]
    [InlineData("Stolen")]
    public async Task RemoveCopy_withANonReason_is400Problem(string reason)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/copies/4/removal",
            new { reason, removedOn = "2026-03-09" }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveCopyFromCollection>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveCopy_onAMissingCopy_is404()
    {
        _dispatcher.Send(Arg.Any<RemoveCopyFromCollection>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Copy 4 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/copies/4/removal",
            new { reason = "Sold", removedOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RemoveCopy_onALentCopy_is409()
    {
        _dispatcher.Send(Arg.Any<RemoveCopyFromCollection>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("A copy that is lent out cannot be removed.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/copies/4/removal",
            new { reason = "Sold", removedOn = "2026-03-09" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task RestoreCopy_dispatchesRestoreCopyToCollection()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/copies/4/removal"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RestoreCopyToCollection>(c => c.CopyId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreCopy_onACopyStillOwned_is409()
    {
        _dispatcher.Send(Arg.Any<RestoreCopyToCollection>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("The copy is already in the collection.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/copies/4/removal"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private static BookDetail BookWithCopy(int copyId, string? isbn = "9780575055483") => new(
        5, "Mort", BookCategory.Fiction, BookStatus.Read, 0, null, "https://covers/mort.jpg", new DateTime(2026, 1, 1),
        [new WorkDetail(1, "Mort", null, "Terry Pratchett", 2, "1987", [])],
        [new EditionDetail(3, isbn, BookFormat.Hardcover, "Hardcover", null, "", null, false,
            [new CopyDetail(copyId, BookCondition.Good, null, null)])],
        [], null);

    [Fact]
    public async Task AddCopyToWishlist_addsTheBookAtMediumPriority()
    {
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(BookWithCopy(4));
        _dispatcher.Query(Arg.Any<GetWishlistDuplicate>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistDuplicate(null, null));
        _dispatcher.Query(Arg.Any<GetWishlistItemExists>(), Arg.Any<CancellationToken>()).Returns(false);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/5/copies/4/wishlist"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Added", (await ReadAsync(response)).GetProperty("outcome").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddWishlistItem>(c => c.Title == "Mort" && c.Priority == WishlistPriority.Medium
                && c.Isbns.SequenceEqual(new[] { "9780575055483" }) && c.CoverUrl == "https://covers/mort.jpg"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddCopyToWishlist_whenAlreadyThere_addsNothing()
    {
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(BookWithCopy(4));
        _dispatcher.Query(Arg.Any<GetWishlistDuplicate>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistDuplicate(null, 9));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/5/copies/4/wishlist"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("AlreadyOnWishlist", (await ReadAsync(response)).GetProperty("outcome").GetString());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddWishlistItem>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddCopyToWishlist_onACopyOfAnotherBook_is404()
    {
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(BookWithCopy(8));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/books/5/copies/4/wishlist"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task UpdateWork_domainRefusal_is409WithItsMessage()
    {
        _dispatcher.Send(Arg.Any<UpdateWork>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException("A work needs at least one contributor (author, editor, or other role).")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3", WorkBody(contributors: [], authors: [])));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("at least one contributor", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task UpdateWork_onAMissingWork_is404()
    {
        _dispatcher.Send(Arg.Any<UpdateWork>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new NotFoundException("Work 3 not found.")));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/works/3", WorkBody()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
