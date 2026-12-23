using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Series;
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

// POST /api/recon/collections/flag behind a TestServer, with the dispatcher and
// the AI provider stubbed.
[Trait("Category", TestCategories.Unit)]
public class ReconFlagEndpointTests
{
    private const string Url = "/api/recon/collections/flag";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();

    private static readonly CollectionFlagBook Crew = new(11, "Skeleton Crew", null, "Stephen King", 1985, null);
    private static readonly CollectionFlagBook Mort = new(12, "Mort", null, "Terry Pratchett", 1987, "Discworld");

    private async Task<WebApplication> StartAsync(bool providerConfigured = true)
    {
        var options = providerConfigured
            ? new AIOptions
            {
                DefaultProvider = AIProvider.Anthropic,
                Anthropic = new AnthropicOptions { ApiKey = "key" },
            }
            : new AIOptions();
        var factory = Substitute.For<AIProviderFactory>(_dispatcher, Options.Create(options), NullLoggerFactory.Instance);
        factory.Initialize();
        factory.GetService().Returns(_ai);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddSingleton(Substitute.For<SeriesMatchService>(_dispatcher));
        builder.Services.AddSingleton(factory);
        builder.Services.AddSingleton(new BookPhotoMatcher(Substitute.For<IBookLookupService>(), _dispatcher, factory, NullLogger<BookPhotoMatcher>.Instance));
        builder.Services.AddSingleton(Options.Create(options));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseAntiforgery();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> PostAsync(WebApplication app, string url, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return app.GetTestClient().SendAsync(request);
    }

    private void Candidates(bool hasMore, params CollectionFlagBook[] books) =>
        _dispatcher.Query(Arg.Any<GetCollectionFlagCandidates>(), Arg.Any<CancellationToken>())
            .Returns(new CollectionFlagCandidates(books, hasMore));

    [Fact]
    public async Task Flag_noCandidates_answersZeros_andMakesNoAiCall()
    {
        await using var app = await StartAsync();
        Candidates(false);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetProperty("checkedCount").GetInt32());
        Assert.Equal(0, json.GetProperty("flaggedCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("lastBookId").ValueKind);
        Assert.False(json.GetProperty("hasMore").GetBoolean());
        await _ai.DidNotReceiveWithAnyArgs().FindProbableCollectionsAsync(default!, default);
    }

    [Fact]
    public async Task Flag_dispatchesTheIdsTheAiNamed_andAnswersTheCounts()
    {
        await using var app = await StartAsync();
        Candidates(true, Crew, Mort);
        _ai.FindProbableCollectionsAsync(Arg.Any<IReadOnlyList<CollectionFlagBook>>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<int>?)[11]);
        _dispatcher.Send(Arg.Any<FlagSuspectedCollections>(), Arg.Any<CancellationToken>()).Returns(1);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("checkedCount").GetInt32());
        Assert.Equal(1, json.GetProperty("flaggedCount").GetInt32());
        Assert.Equal(12, json.GetProperty("lastBookId").GetInt32());
        Assert.True(json.GetProperty("hasMore").GetBoolean());
        await _ai.Received(1).FindProbableCollectionsAsync(
            Arg.Is<IReadOnlyList<CollectionFlagBook>>(b => b.Select(x => x.Id).SequenceEqual(new[] { 11, 12 })),
            Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            Arg.Is<FlagSuspectedCollections>(c => c.BookIds.SequenceEqual(new[] { 11 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Flag_aiNamesNone_flagsNothing_andStillReportsThePage()
    {
        await using var app = await StartAsync();
        Candidates(false, Mort);
        _ai.FindProbableCollectionsAsync(Arg.Any<IReadOnlyList<CollectionFlagBook>>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<int>?)[]);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, json.GetProperty("checkedCount").GetInt32());
        Assert.Equal(0, json.GetProperty("flaggedCount").GetInt32());
        Assert.False(json.GetProperty("hasMore").GetBoolean());
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(FlagSuspectedCollections)!, default);
    }

    [Fact]
    public async Task Flag_unusableAiAnswer_is502_andFlagsNothing()
    {
        await using var app = await StartAsync();
        Candidates(false, Crew);
        _ai.FindProbableCollectionsAsync(Arg.Any<IReadOnlyList<CollectionFlagBook>>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<int>?)null);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(FlagSuspectedCollections)!, default);
    }

    [Fact]
    public async Task Flag_failingAiCall_is502()
    {
        await using var app = await StartAsync();
        Candidates(false, Crew);
        _ai.FindProbableCollectionsAsync(Arg.Any<IReadOnlyList<CollectionFlagBook>>(), Arg.Any<CancellationToken>())
            .Throws(new HttpRequestException("boom"));

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Flag_noProvider_is503()
    {
        await using var app = await StartAsync(providerConfigured: false);
        Candidates(false, Crew);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().FindProbableCollectionsAsync(default!, default);
    }

    [Fact]
    public async Task Flag_unavailableProvider_is400()
    {
        await using var app = await StartAsync();
        Candidates(false, Crew);

        var response = await PostAsync(app, Url + "?provider=MicrosoftFoundry");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().FindProbableCollectionsAsync(default!, default);
    }

    [Fact]
    public async Task Flag_passesAfterIdAndTheBatchSizeToTheQuery()
    {
        await using var app = await StartAsync();
        Candidates(false);

        var response = await PostAsync(app, Url, new { afterId = 40 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetCollectionFlagCandidates>(q => q.AfterId == 40 && q.Limit == ReconEndpoints.FlagBatchSize),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Flag_withoutABody_queriesFromTheStart()
    {
        await using var app = await StartAsync();
        Candidates(false);

        var response = await PostAsync(app, Url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetCollectionFlagCandidates>(q => q.AfterId == null), Arg.Any<CancellationToken>());
    }
}
