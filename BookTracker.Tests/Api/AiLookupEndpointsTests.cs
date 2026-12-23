using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Genres;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The provider list, the optional provider choice on the AI-calling lookups,
// AI genres on the ISBN lookup and the photo-to-ISBN read, behind a TestServer.
[Trait("Category", TestCategories.Unit)]
public class AiLookupEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private AIProviderFactory _factory = null!;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

    private static readonly BookLookupResult Hit = new(
        Isbn: "9780552124751", Title: "The Colour of Magic", Subtitle: null, Author: "Terry Pratchett",
        Publisher: "Corgi", GenreCandidates: ["Fantasy"], DatePrinted: null, CoverUrl: null, Source: "Open Library");

    private static readonly GenrePickerOption Fiction = new(1, "Fiction", null, null);
    private static readonly GenrePickerOption Fantasy = new(2, "Fantasy", 1, "Fiction");
    private static readonly GenrePickerOption Comic = new(3, "Comic Fantasy", 2, "Fantasy");
    private static readonly GenrePickerOption Mystery = new(4, "Mystery", null, null);
    private static readonly GenrePickerOption Cosy = new(5, "Cosy", 4, "Mystery");

    private async Task<WebApplication> StartAsync(
        AIProvider defaultProvider = AIProvider.Anthropic, bool anthropic = true, bool azure = true)
    {
        var options = new AIOptions { DefaultProvider = defaultProvider };
        if (anthropic) options.Anthropic = new AnthropicOptions { ApiKey = "key" };
        if (azure) options.AzureOpenAI = new AzureOpenAIOptions { Endpoint = "https://example.invalid/", ApiKey = "key", Deployment = "gpt" };
        _factory = Substitute.For<AIProviderFactory>(_dispatcher, Options.Create(options), NullLoggerFactory.Instance);
        _factory.Initialize();
        _factory.GetService().Returns(_ai);
        _dispatcher.Query(Arg.Any<FindEditionByIsbn>(), Arg.Any<CancellationToken>()).Returns((ExistingBookMatch?)null);
        _dispatcher.Query(Arg.Any<GetGenreOptions>(), Arg.Any<CancellationToken>())
            .Returns([Fiction, Fantasy, Comic, Mystery, Cosy]);
        _lookup.LookupByIsbnAsync("9780552124751", Arg.Any<CancellationToken>()).Returns(Hit);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(_lookup);
        builder.Services.AddSingleton(Substitute.For<SeriesMatchService>(_dispatcher));
        builder.Services.AddSingleton(_factory);
        builder.Services.AddSingleton(new BookPhotoMatcher(_lookup, _dispatcher, _factory, NullLogger<BookPhotoMatcher>.Instance));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseAntiforgery();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static List<int> Ids(JsonElement array) => array.EnumerateArray().Select(e => e.GetInt32()).ToList();

    private void RuleBasedGenres(params int[] ids) =>
        _dispatcher.Query(Arg.Any<MatchGenres>(), Arg.Any<CancellationToken>()).Returns(ids);

    private void AiSuggests(params string[] names) =>
        _ai.SuggestGenresAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new GenreSuggestionResult(names, "why"));

    [Fact]
    public async Task Providers_listsTheAvailableOnes_withTheConfiguredDefault()
    {
        await using var app = await StartAsync(AIProvider.AzureOpenAI);

        var response = await app.GetTestClient().GetAsync("/api/ai/providers");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(["Anthropic", "AzureOpenAI"], body.GetProperty("providers").EnumerateArray().Select(e => e.GetString()).ToList());
        Assert.Equal("AzureOpenAI", body.GetProperty("defaultProvider").GetString());
    }

    [Fact]
    public async Task Providers_defaultsToTheFirstAvailable_whenTheConfiguredOneIsNot()
    {
        await using var app = await StartAsync(AIProvider.MicrosoftFoundry);

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/ai/providers"));

        Assert.Equal("Anthropic", body.GetProperty("defaultProvider").GetString());
    }

    [Fact]
    public async Task Providers_withOnlyAzureConfigured_andAnthropicDefault_defaultsToAzure()
    {
        await using var app = await StartAsync(AIProvider.Anthropic, anthropic: false);

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/ai/providers"));

        Assert.Equal(["AzureOpenAI"], body.GetProperty("providers").EnumerateArray().Select(e => e.GetString()).ToList());
        Assert.Equal("AzureOpenAI", body.GetProperty("defaultProvider").GetString());
    }

    [Fact]
    public async Task Providers_withNoneConfigured_isEmptyWithNullDefault()
    {
        await using var app = await StartAsync(anthropic: false, azure: false);

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/ai/providers"));

        Assert.Empty(body.GetProperty("providers").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("defaultProvider").ValueKind);
    }

    [Fact]
    public async Task IsbnLookup_withAnUnavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?provider=MicrosoftFoundry");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("provider", out _));
        Assert.Equal(AIProvider.Anthropic, _factory.ActiveProvider);
    }

    [Fact]
    public async Task IsbnLookup_withAnUnknownProviderName_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?provider=Nonsense");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task IsbnLookup_withAnAvailableProvider_switchesToIt()
    {
        RuleBasedGenres();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?provider=AzureOpenAI");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AIProvider.AzureOpenAI, _factory.ActiveProvider);
    }

    [Fact]
    public async Task IsbnLookup_withTheFlagOff_asksNoAi()
    {
        RuleBasedGenres(Fiction.Id);
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751"));

        Assert.Equal([1], Ids(body.GetProperty("matchedGenreIds")));
        Assert.Empty(body.GetProperty("aiGenreIds").EnumerateArray());
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task IsbnLookup_withTheFlagOn_andTopLevelOnly_addsAiGenresWithTheirParents()
    {
        RuleBasedGenres(Fiction.Id);
        AiSuggests(" cosy ", "Not In Taxonomy", "Fiction");
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?askAiForGenres=true"));

        Assert.Equal([1, 5, 4], Ids(body.GetProperty("matchedGenreIds")));
        Assert.Equal([5, 4], Ids(body.GetProperty("aiGenreIds")));
        await _ai.Received(1).SuggestGenresAsync("The Colour of Magic", "Terry Pratchett", null,
            Arg.Is<IReadOnlyList<string>>(g => g.SequenceEqual(new[] { "Fiction" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task IsbnLookup_withTheFlagOn_andAChildAlreadyMatched_asksNoAi()
    {
        RuleBasedGenres(Fiction.Id, Fantasy.Id);
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?askAiForGenres=true"));

        Assert.Equal([1, 2], Ids(body.GetProperty("matchedGenreIds")));
        Assert.Empty(body.GetProperty("aiGenreIds").EnumerateArray());
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task IsbnLookup_withTheFlagOn_andNoProvider_asksNoAi()
    {
        RuleBasedGenres();
        await using var app = await StartAsync(anthropic: false, azure: false);

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?askAiForGenres=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task IsbnLookup_whenTheProviderThrows_keepsTheRuleBasedGenres()
    {
        RuleBasedGenres(Fiction.Id);
        _ai.SuggestGenresAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(),
                Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751?askAiForGenres=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal([1], Ids(body.GetProperty("matchedGenreIds")));
        Assert.Empty(body.GetProperty("aiGenreIds").EnumerateArray());
    }

    private static HttpRequestMessage PhotoIsbnRequest(
        string path = "/api/lookups/photo/isbn", int count = 1, string contentType = "image/jpeg",
        byte[]? payload = null, string field = "photo")
    {
        var form = new MultipartFormDataContent();
        for (var i = 0; i < count; i++)
        {
            var file = new ByteArrayContent(payload ?? Jpeg);
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, field, $"photo{i}.jpg");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    [Fact]
    public async Task PhotoIsbn_withNoProvider_is503()
    {
        await using var app = await StartAsync(anthropic: false, azure: false);

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task PhotoIsbn_withAnUnavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest("/api/lookups/photo/isbn?provider=MicrosoftFoundry"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PhotoIsbn_withANonJpeg_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(contentType: "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("photo", out _));
    }

    [Fact]
    public async Task PhotoIsbn_withNonJpegBytes_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(payload: [1, 2, 3, 4]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PhotoIsbn_withATooBigPhoto_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            PhotoIsbnRequest(payload: new byte[LookupEndpoints.MaxPhotoBytes + 1]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task PhotoIsbn_withoutExactlyOnePhoto_is400(int count)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(count: count));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PhotoIsbn_whenNothingIsRead_is422()
    {
        _ai.ExtractIsbnFromImageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task PhotoIsbn_returnsTheIsbn_usingTheChosenProvider()
    {
        _ai.ExtractIsbnFromImageAsync(Convert.ToBase64String(Jpeg), Arg.Any<CancellationToken>()).Returns("9780552124751");
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest("/api/lookups/photo/isbn?provider=AzureOpenAI"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("9780552124751", (await ReadAsync(response)).GetProperty("isbn").GetString());
        Assert.Equal(AIProvider.AzureOpenAI, _factory.ActiveProvider);
    }

    [Fact]
    public async Task Photo_withAnUnavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            PhotoIsbnRequest("/api/lookups/photo?provider=MicrosoftFoundry", field: "photos"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private const string ContentsPath = "/api/books/7/contents/photos";

    private static readonly ContentsPageWorks ContentsWorks = new(
        [new ComparisonWork(1, "Orchard of Salt", "Ada Fenwick"), new ComparisonWork(2, "Lantern Keepers", "Ada Fenwick")],
        [new ComparisonWork(9, "Glass Weather", "Ines Okafor")]);

    private void ContentsRead(ContentsPageReading? reading)
    {
        _dispatcher.Query(Arg.Any<GetContentsPageWorks>(), Arg.Any<CancellationToken>()).Returns(ContentsWorks);
        _ai.ReadContentsFromImagesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(reading);
    }

    [Fact]
    public async Task Contents_withNoProvider_is503()
    {
        await using var app = await StartAsync(anthropic: false, azure: false);

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, field: "photos"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Contents_withAnUnavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            PhotoIsbnRequest(ContentsPath + "?provider=MicrosoftFoundry", field: "photos"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task Contents_withTheWrongNumberOfPhotos_is400(int count)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, count: count, field: "photos"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Contents_forAnUnknownBook_is404()
    {
        _dispatcher.Query(Arg.Any<GetContentsPageWorks>(), Arg.Any<CancellationToken>()).Returns((ContentsPageWorks?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, field: "photos"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _ai.DidNotReceive().ReadContentsFromImagesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Contents_whenNothingIsRead_is422()
    {
        ContentsRead(null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, field: "photos"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Contents_withNoLines_is422()
    {
        ContentsRead(new ContentsPageReading(false, []));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, field: "photos"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Contents_whenTheProviderThrows_is502_withoutItsText()
    {
        _dispatcher.Query(Arg.Any<GetContentsPageWorks>(), Arg.Any<CancellationToken>()).Returns(ContentsWorks);
        _ai.ReadContentsFromImagesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("secret provider detail"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(PhotoIsbnRequest(ContentsPath, field: "photos"));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("secret provider detail", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Contents_comparesTheReadingWithTheBooksWorks_usingTheChosenProvider()
    {
        ContentsRead(new ContentsPageReading(true,
        [
            new ContentsPageLine("orchard of salt", null, false),
            new ContentsPageLine("Glass Weather", "Ines Okafor", false),
            new ContentsPageLine("Tide Tables", null, false),
            new ContentsPageLine("Gr", null, true),
        ]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            PhotoIsbnRequest(ContentsPath + "?provider=AzureOpenAI", count: 2, field: "photos"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.True(body.GetProperty("looksLikeChapters").GetBoolean());
        var lines = body.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(["OnBook", "ExistingWork", "New", "New"], lines.Select(l => l.GetProperty("status").GetString()));
        Assert.Equal(1, lines[0].GetProperty("matchedWorkId").GetInt32());
        Assert.Equal("Glass Weather", lines[1].GetProperty("matchedWorkTitle").GetString());
        Assert.Equal("Ines Okafor", lines[1].GetProperty("matchedWorkAuthor").GetString());
        Assert.True(lines[3].GetProperty("unreadable").GetBoolean());
        var notOnPage = body.GetProperty("notOnPage").EnumerateArray().ToList();
        Assert.Equal("Lantern Keepers", Assert.Single(notOnPage).GetProperty("title").GetString());
        Assert.Equal(AIProvider.AzureOpenAI, _factory.ActiveProvider);
        await _ai.Received(1).ReadContentsFromImagesAsync(
            Arg.Is<IReadOnlyList<string>>(p => p.Count == 2), Arg.Any<CancellationToken>());
    }
}
