using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Tests.Services;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Assistant;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The assistant turn route behind a TestServer with the real /api group, rate
// limiter and token protector, and the assistant itself stubbed.
[Trait("Category", TestCategories.Unit)]
public class AssistantEndpointsTests
{
    private const string Route = "/api/assistant/add-book/turns";
    private const string CoverUrl = "https://covers.openlibrary.org/b/id/1-M.jpg";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    private readonly IAddBookAssistant _assistant = Substitute.For<IAddBookAssistant>();
    private readonly IDataProtectionProvider _keys = new EphemeralDataProtectionProvider();

    public AssistantEndpointsTests()
    {
        _assistant.RunTurnAsync(Arg.Any<AddBookAssistantTurn>(), Arg.Any<CancellationToken>())
            .Returns(call => new AddBookAssistantReply(
                "Is it the Ace paperback?",
                [new ProposedFieldChange("title", "Dune", new FieldSource(FieldSource.AskedKind))],
                AddBookConversationProtectorTests.Transcript,
                new ProposedCover(CoverUrl, new FieldSource(FieldSource.CatalogueKind, Url: CoverUrl)),
                new ProposedCrop(1, 0.1, 0.2, 0.5, 0.6, 1),
                new ProposedSet("Minerva Library", 2, 7, new FieldSource(FieldSource.PhotoKind, Photo: 1))));
    }

    private async Task<WebApplication> StartAsync(string environment = "Production", bool configured = true)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddSingleton(Substitute.For<IDispatcher>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton(Substitute.For<AIProviderFactory>(Substitute.For<IDispatcher>(), Options.Create(new AIOptions()), NullLoggerFactory.Instance));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(_keys);
        builder.Services.AddSingleton<AddBookConversationProtector>();
        var factory = Substitute.For<AddBookAssistantFactory>(
            Substitute.For<IDispatcher>(), Substitute.For<IBookLookupService>(), Substitute.For<ICoverImageDownloader>(),
            Options.Create(new AIOptions()), NullLoggerFactory.Instance);
        factory.Create().Returns(configured ? _assistant : null);
        builder.Services.AddSingleton(factory);

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage Turn(
        string message = "What is this book?",
        string? draft = null,
        string? conversation = null,
        int photos = 1,
        byte[]? photo = null,
        bool signedIn = true,
        params (string Name, string Value)[] extra)
    {
        var form = new MultipartFormDataContent { { new StringContent(message), "message" } };
        if (draft is not null) form.Add(new StringContent(draft), "draft");
        if (conversation is not null) form.Add(new StringContent(conversation), "conversation");
        foreach (var (name, value) in extra) form.Add(new StringContent(value), name);
        for (var i = 0; i < photos; i++)
        {
            var file = new ByteArrayContent(photo ?? Jpeg);
            file.Headers.ContentType = new("image/jpeg");
            form.Add(file, "photos", $"p{i}.jpg");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, Route) { Content = form };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        if (signedIn) request.Headers.Add(UserActivityProcessor.PrincipalNameHeader, "drew@example.com");
        return request;
    }

    private static async Task<AddBookAssistantTurnResponse> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AddBookAssistantTurnResponse>(JsonSerializerOptions.Web))!;
    }

    [Fact]
    public async Task AFirstTurn_AnswersWithTheReply_TheChanges_AndAToken()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var body = await ReadAsync(await client.SendAsync(Turn(draft: """{"title":"Dun"}""", photos: 2)));

        Assert.Equal("Is it the Ace paperback?", body.Reply);
        Assert.Equal("Dune", Assert.Single(body.Changes).Value);
        Assert.Equal(CoverUrl, body.Cover!.Url);
        Assert.Equal(new ProposedCrop(1, 0.1, 0.2, 0.5, 0.6, 1), body.Crop);
        Assert.Equal(new ProposedSet("Minerva Library", 2, 7, new FieldSource(FieldSource.PhotoKind, Photo: 1)), body.Set);
        Assert.True(app.Services.GetRequiredService<AddBookConversationProtector>().TryUnprotect(body.Conversation, out var transcript));
        Assert.Equal(["r1"], transcript.CatalogueResultIds);
        await _assistant.Received(1).RunTurnAsync(
            Arg.Is<AddBookAssistantTurn>(t => t.Message == "What is this book?" && t.Transcript == null
                && t.Draft.Title == "Dun" && t.Photos.Count == 2 && t.Photos[0] == Convert.ToBase64String(Jpeg)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheNextTurn_CarriesTheTranscriptBackToTheAssistant()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();
        var first = await ReadAsync(await client.SendAsync(Turn()));

        await ReadAsync(await client.SendAsync(Turn(message: "Yes, the Ace one.", conversation: first.Conversation, photos: 0)));

        await _assistant.Received(1).RunTurnAsync(
            Arg.Is<AddBookAssistantTurn>(t => t.Message == "Yes, the Ace one." && t.Photos.Count == 0
                && t.Transcript != null && t.Transcript.Messages.Count == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ATokenWithAnAlteredTranscript_IsRefusedWith400()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();
        var token = (await ReadAsync(await client.SendAsync(Turn()))).Conversation.ToCharArray();
        token[token.Length / 2] = token[token.Length / 2] == 'A' ? 'B' : 'A';
        var altered = AddBookConversationProtectorTests.Transcript with { CatalogueResultIds = ["r1", "r99"] };
        var foreign = _keys.CreateProtector("BookTracker.Something.Else").ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(altered), DateTimeOffset.UtcNow.AddHours(1));
        _assistant.ClearReceivedCalls();

        var tampered = await client.SendAsync(Turn(conversation: new string(token)));
        var otherPurpose = await client.SendAsync(Turn(conversation: foreign));

        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, otherPurpose.StatusCode);
        Assert.Contains("\"conversation\"", await tampered.Content.ReadAsStringAsync());
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task ToolAndUrlFields_AreIgnored_AndNeverReachTheAssistant()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        await ReadAsync(await client.SendAsync(Turn(
            draft: """{"title":"Dun","tool":"delete_book","url":"https://evil.example/"}""",
            extra: [("tool", "delete_book"), ("url", "https://evil.example/")])));

        var turn = (AddBookAssistantTurn)_assistant.ReceivedCalls().Single().GetArguments()[0]!;
        Assert.Equal(new AddBookDraft(Title: "Dun"), turn.Draft);
        Assert.DoesNotContain("evil", JsonSerializer.Serialize(turn));
        Assert.DoesNotContain("delete_book", JsonSerializer.Serialize(turn));
    }

    [Fact]
    public async Task TheWaitingProposals_ReachTheAssistant()
    {
        await using var app = await StartAsync();

        await ReadAsync(await app.GetTestClient().SendAsync(Turn(
            extra: [("waiting", """{"fields":[{"field":"publisher","value":"Ace"}],"cover":true}""")])));

        var turn = (AddBookAssistantTurn)_assistant.ReceivedCalls().Single().GetArguments()[0]!;
        Assert.Equal(new WaitingField("publisher", "Ace"), Assert.Single(turn.Waiting!.Fields!));
        Assert.True(turn.Waiting.Cover);
        Assert.False(turn.Waiting.Crop);
    }

    [Fact]
    public async Task WaitingThatIsNotJson_IsA400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Turn(extra: [("waiting", "{nope")]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"waiting\"", await response.Content.ReadAsStringAsync());
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task ADraftOverTheCap_IsA400_BeforeTheAssistantRuns()
    {
        await using var app = await StartAsync();
        var draft = "{\"notes\":\"" + new string('x', AssistantEndpoints.MaxDraftLength) + "\"}";

        var response = await app.GetTestClient().SendAsync(Turn(draft: draft));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"draft\"", await response.Content.ReadAsStringAsync());
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task AFailingAssistant_Is_A502_WithAFixedDetail_NotTheProviderText()
    {
        _assistant.RunTurnAsync(Arg.Any<AddBookAssistantTurn>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("401 invalid key sk-ant-secret-123"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Turn());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("The assistant could not answer; try again.", body);
        Assert.DoesNotContain("sk-ant-secret-123", body);
    }

    [Fact]
    public async Task FivePhotos_AreA400_BeforeTheAssistantRuns()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Turn(photos: 5));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"photos\"", await response.Content.ReadAsStringAsync());
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task APhotoThatIsNotAJpeg_IsA400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Turn(photo: Encoding.ASCII.GetBytes("GIF89a....")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task ABlankMessage_IsA400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Turn(message: "  "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task WithoutAnthropic_TheRouteAnswers503()
    {
        await using var app = await StartAsync(configured: false);

        var response = await app.GetTestClient().SendAsync(Turn());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task WithoutTheEasyAuthPrincipal_OutsideDevelopment_IsA401()
    {
        await using var app = await StartAsync("Production");

        var response = await app.GetTestClient().SendAsync(Turn(signedIn: false));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_assistant.ReceivedCalls());
    }

    [Fact]
    public async Task WithoutTheEasyAuthPrincipal_InDevelopment_IsAllowed()
    {
        await using var app = await StartAsync(Environments.Development);

        await ReadAsync(await app.GetTestClient().SendAsync(Turn(signedIn: false)));
    }

    [Fact]
    public async Task TheRoute_CarriesTheAssistantTurnsPolicy()
    {
        await using var app = await StartAsync();

        var endpoint = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == Route);

        Assert.Equal(AssistantEndpoints.RateLimitPolicy, endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal("assistant-turns", AssistantEndpoints.RateLimitPolicy);
        Assert.Equal(10, AssistantEndpoints.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), AssistantEndpoints.RateLimitWindow);
    }

    // A turn is one request, so it takes one permit however many tool calls
    // the assistant makes inside it: ten turns fill the window, the eleventh is a 429.
    [Fact]
    public async Task TheEleventhTurnInAMinute_IsA429_AndTheOtherWindowsAreUntouched()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < AssistantEndpoints.PermitLimit; i++)
            await ReadAsync(await client.SendAsync(Turn()));

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(Turn())).StatusCode);
        // An empty query is refused as a 400 by the handler itself, which is reached only
        // when the cross-site check and the AI window both let the request through.
        var advice = new HttpRequestMessage(HttpMethod.Post, "/api/ai/advice")
        {
            Content = new StringContent("""{"query":""}""", Encoding.UTF8, "application/json"),
        };
        advice.Headers.Add("X-Requested-With", "XMLHttpRequest");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(advice)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/online/isbn/123")).StatusCode);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task ARefusedRequest_TakesNoPermitFromTheAssistantWindow(string site)
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < AssistantEndpoints.PermitLimit + 5; i++)
        {
            var request = Turn();
            request.Headers.Add("Sec-Fetch-Site", site);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        }

        await ReadAsync(await client.SendAsync(Turn()));
        Assert.Single(_assistant.ReceivedCalls());
    }
}
