using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services.Covers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// POST /api/books/{id}/cover behind a TestServer with the real antiforgery
// middleware in the pipeline, cover storage stubbed and the commands captured
// off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class CoverUploadEndpointTests
{
    private const string BlobUrl = "https://covers.example/editions/7/abc.jpg";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookCoverStorage _storage = Substitute.For<IBookCoverStorage>();

    private static BookDetail Detail(params int[] editionIds) => new(
        3, "Mort", BookCategory.Fiction, BookStatus.Unread, 0, null, null, DateTime.UtcNow,
        [], editionIds.Select(id => new EditionDetail(id, null, BookFormat.Hardcover, "Hardcover", null, "", null, false, [])).ToList(),
        [], null);

    private async Task<WebApplication> StartAsync(bool storageEnabled = true, BookDetail? detail = null)
    {
        _storage.IsEnabled.Returns(storageEnabled);
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(BlobUrl);
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>())
            .Returns(detail ?? Detail(7, 8));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<BookTracker.Web.Services.IBookLookupService>());
        builder.Services.AddTransient<BookTracker.Web.Services.SeriesMatchService>();
        builder.Services.AddSingleton(new CoverPhotoUploader(_storage, NullLogger<CoverPhotoUploader>.Instance));

        var app = builder.Build();
        app.UseAntiforgery();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage CoverRequest(
        int count = 1, string contentType = "image/jpeg", int bytes = 4, bool withHeader = true, string path = "/api/books/3/cover")
    {
        var form = new MultipartFormDataContent { { new StringContent("x"), "other" } };
        for (var i = 0; i < count; i++)
        {
            var file = new ByteArrayContent(bytes == Jpeg.Length ? Jpeg : new byte[bytes]);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, "cover", $"cover{i}.jpg");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        if (withHeader) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task CrossSiteUpload_is403_andTheFormIsNeverRead()
    {
        await using var app = await StartAsync();
        var request = CoverRequest();
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task NotAForm_is400()
    {
        await using var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/books/3/cover") { Content = JsonContent.Create(new { }) };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Send the body as multipart/form-data.", (await ReadAsync(response)).GetProperty("errors").GetProperty("body")[0].GetString());
    }

    [Fact]
    public async Task BodyOverTheRoutesCap_is413()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest(bytes: (int)BookEndpoints.MaxCoverRequestBytes + 1));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Upload_setsTheCoverOnTheFirstEditionAndTheBook()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(BlobUrl, (await ReadAsync(response)).GetProperty("coverUrl").GetString());
        await _storage.Received(1).UploadAsync(
            Arg.Is<byte[]>(b => b.SequenceEqual(Jpeg)), "image/jpeg", "editions/7", Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            Arg.Is<SetEditionCover>(c => c.EditionId == 7 && c.Url == BlobUrl && c.IsUserSupplied),
            Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            Arg.Is<SetBookCover>(c => c.BookId == 3 && c.Url == BlobUrl), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StorageNotConfigured_is503_beforeAnythingIsRead()
    {
        await using var app = await StartAsync(storageEnabled: false);

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task WrongNumberOfFiles_is400OnCover(int count)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest(count: count));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadAsync(response)).GetProperty("errors").GetProperty("cover").GetArrayLength());
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task NonJpeg_is400OnCover()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest(contentType: "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "The cover photo must be a JPEG image.",
            (await ReadAsync(response)).GetProperty("errors").GetProperty("cover")[0].GetString());
    }

    [Fact]
    public async Task OversizePhoto_is400OnCover()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest(bytes: (int)LookupEndpoints.MaxPhotoBytes + 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "The cover photo must be at most 4 MiB.",
            (await ReadAsync(response)).GetProperty("errors").GetProperty("cover")[0].GetString());
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task MissingBook_is404()
    {
        await using var app = await StartAsync();
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns((BookDetail?)null);

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task BookWithoutAnEdition_is404()
    {
        await using var app = await StartAsync(detail: Detail());

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ImageRefusedByTheProcessor_is400OnCover_andSetsNothing()
    {
        await using var app = await StartAsync();
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoverImageRefusedException("over the pixel cap"));

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "That image couldn't be read, or is larger than 40 megapixels.",
            (await ReadAsync(response)).GetProperty("errors").GetProperty("cover")[0].GetString());
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetEditionCover>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookCover>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UploadFailure_is502CarryingTheUploadersMessage_andSetsNothing()
    {
        await using var app = await StartAsync();
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("blob down"));

        var response = await app.GetTestClient().SendAsync(CoverRequest());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(
            "Upload failed. Try again or check the file.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetEditionCover>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<SetBookCover>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutXRequestedWith_is403FromTheGroupFilter()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(CoverRequest(withHeader: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task CrossSite_is403()
    {
        await using var app = await StartAsync();
        var request = CoverRequest();
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
