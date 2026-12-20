using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data;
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

// The edition-image routes behind a TestServer with cover storage stubbed and
// the commands captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class EditionImageEndpointsTests
{
    private const string BlobUrl = "https://covers.example/images/7/abc.jpg?v=1";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookCoverStorage _storage = Substitute.For<IBookCoverStorage>();

    private async Task<WebApplication> StartAsync(bool storageEnabled = true, bool editionExists = true)
    {
        _storage.IsEnabled.Returns(storageEnabled);
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(BlobUrl);
        _dispatcher.Query(Arg.Any<GetEditionForEdit>(), Arg.Any<CancellationToken>())
            .Returns(editionExists ? new EditionForEdit(7, 3, null, BookFormat.Hardcover, null, null, DatePrecision.Year, null) : null);
        _dispatcher.Send(Arg.Any<AddEditionImage>(), Arg.Any<CancellationToken>()).Returns(41);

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
        builder.Services.AddSingleton(_storage);
        builder.Services.AddSingleton(new CoverPhotoUploader(_storage, NullLogger<CoverPhotoUploader>.Instance));

        var app = builder.Build();
        app.UseAntiforgery();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage UploadRequest(
        int count = 1, string contentType = "image/jpeg", string? kind = "Inscription", string? caption = "To Anne", string? copyId = "5")
    {
        var form = new MultipartFormDataContent();
        for (var i = 0; i < count; i++)
        {
            var file = new ByteArrayContent(Jpeg);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, "image", $"photo{i}.jpg");
        }
        if (kind is not null) form.Add(new StringContent(kind), "kind");
        if (caption is not null) form.Add(new StringContent(caption), "caption");
        if (copyId is not null) form.Add(new StringContent(copyId), "copyId");
        return Api(HttpMethod.Post, "/api/editions/7/images", form);
    }

    private static HttpRequestMessage Api(HttpMethod method, string url, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Upload_storesUnderTheEditionsImagePrefix_andAddsTheImage()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(41, body.GetProperty("imageId").GetInt32());
        Assert.Equal(BlobUrl, body.GetProperty("url").GetString());
        await _storage.Received(1).UploadAsync(
            Arg.Is<byte[]>(b => b.SequenceEqual(Jpeg)), "image/jpeg",
            Arg.Is<string>(k => System.Text.RegularExpressions.Regex.IsMatch(k, "^images/7/[0-9a-f]{32}$")),
            Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddEditionImage>(c => c.EditionId == 7 && c.Kind == EditionImageKind.Inscription
                && c.Url == BlobUrl && c.Caption == "To Anne" && c.CopyId == 5),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_withoutCaptionOrCopy_addsThemAsNull()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(UploadRequest(kind: "front", caption: null, copyId: null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddEditionImage>(c => c.Kind == EditionImageKind.Front && c.Caption == null && c.CopyId == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_withStorageNotConfigured_is503()
    {
        await using var app = await StartAsync(storageEnabled: false);

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddEditionImage>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, "image/jpeg", "Front", "image")]
    [InlineData(2, "image/jpeg", "Front", "image")]
    [InlineData(1, "application/pdf", "Front", "image")]
    [InlineData(1, "image/jpeg", "Sideways", "kind")]
    [InlineData(1, "image/jpeg", "42", "kind")]
    [InlineData(1, "image/jpeg", null, "kind")]
    public async Task Upload_withABadFileOrKind_is400OnThatField_andStoresNothing(int count, string contentType, string? kind, string field)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(UploadRequest(count, contentType, kind));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _));
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Upload_withATooLongCaptionOrABadCopyId_is400()
    {
        await using var app = await StartAsync();

        var longCaption = await app.GetTestClient().SendAsync(UploadRequest(caption: new string('x', EditionImage.CaptionMaxLength + 1)));
        var badCopy = await app.GetTestClient().SendAsync(UploadRequest(copyId: "five"));

        Assert.Equal(HttpStatusCode.BadRequest, longCaption.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badCopy.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Upload_toAMissingEdition_is404_andStoresNothing()
    {
        await using var app = await StartAsync(editionExists: false);

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().UploadAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Upload_whenTheProcessorRefusesTheImage_is400OnImage()
    {
        await using var app = await StartAsync();
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoverImageRefusedException("over the pixel cap"));

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("image", out _));
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddEditionImage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_whenStorageFails_is502()
    {
        await using var app = await StartAsync();
        _storage.UploadAsync(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("blob down"));

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddEditionImage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Upload_whenTheAddIsRefused_deletesTheBlobAndAnswers409()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<AddEditionImage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("An edition can have at most 12 images."));

        var response = await app.GetTestClient().SendAsync(UploadRequest());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await _storage.Received(1).DeleteAsync(BlobUrl, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_deletesTheBlobAfterTheRow_andAnswers204()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<RemoveEditionImage>(), Arg.Any<CancellationToken>()).Returns(BlobUrl);

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Delete, "/api/editions/7/images/41"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RemoveEditionImage>(c => c.EditionId == 7 && c.ImageId == 41), Arg.Any<CancellationToken>());
        await _storage.Received(1).DeleteAsync(BlobUrl, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_ofAMissingImage_is404_andDeletesNoBlob()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<RemoveEditionImage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Image 41 not found on edition 7."));

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Delete, "/api/editions/7/images/41"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    [Fact]
    public async Task Remove_whenTheUrlIsStillACover_deletesNoBlob()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<RemoveEditionImage>(), Arg.Any<CancellationToken>()).Returns((string?)null);

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Delete, "/api/editions/7/images/41"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _storage.DidNotReceiveWithAnyArgs().DeleteAsync(default, default);
    }

    [Fact]
    public async Task UseAsCover_dispatchesTheCommand_andAnswers204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Post, "/api/editions/7/images/41/cover"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<UseEditionImageAsCover>(c => c.EditionId == 7 && c.ImageId == 41), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UseAsCover_ofAMissingImage_is404()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<UseEditionImageAsCover>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Image 41 not found on edition 7."));

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Post, "/api/editions/7/images/41/cover"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Relabel_dispatchesTheCommand()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/images/41",
            JsonContent.Create(new { kind = "Back", caption = "Blurb", copyId = (int?)5 })));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RelabelEditionImage>(c => c.EditionId == 7 && c.ImageId == 41
                && c.Kind == EditionImageKind.Back && c.Caption == "Blurb" && c.CopyId == 5),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Relabel_withAMissingKindOrALongCaption_is400()
    {
        await using var app = await StartAsync();

        var noKind = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/images/41",
            JsonContent.Create(new { caption = "x" })));
        var longCaption = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/images/41",
            JsonContent.Create(new { kind = "Back", caption = new string('x', EditionImage.CaptionMaxLength + 1) })));

        Assert.Equal(HttpStatusCode.BadRequest, noKind.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longCaption.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RelabelEditionImage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Relabel_whenTheRuleRefuses_is409()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<RelabelEditionImage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("That copy is not on this edition."));

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/images/41",
            JsonContent.Create(new { kind = "Back", copyId = 99 })));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Reorder_dispatchesTheIdsInOrder()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/image-order",
            JsonContent.Create(new { imageIds = new[] { 3, 1, 2 } })));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<ReorderEditionImages>(c => c.EditionId == 7 && c.OrderedImageIds.SequenceEqual(new[] { 3, 1, 2 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_withoutIds_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Api(HttpMethod.Put, "/api/editions/7/image-order",
            JsonContent.Create(new { })));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
