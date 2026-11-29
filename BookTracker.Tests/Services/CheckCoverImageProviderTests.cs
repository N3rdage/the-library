using System.Net;
using System.Text;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BookTracker.Tests.Services;

// Each provider behind IAIAssistantService.CheckCoverImageAsync, driven against
// a canned HTTP response: the verdict comes back parsed and one AiUsage command
// is sent; an unusable answer is null.
[Trait("Category", TestCategories.Unit)]
public class CheckCoverImageProviderTests
{
    private const string GoodAnswer = """{"is_this_book": false, "confidence": 85, "reason": "A different title."}""";

    private static readonly string Photo = Convert.ToBase64String([1, 2, 3]);

    private sealed class CannedHandler(string json) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private static string AnthropicJson(string answer) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "test-model",
        content = new[] { new { type = "text", text = answer } },
        stop_reason = "end_turn",
        usage = new { input_tokens = 111, output_tokens = 22 },
    });

    private static string OpenAiJson(string answer) => JsonSerializer.Serialize(new
    {
        id = "chatcmpl-1",
        @object = "chat.completion",
        created = 1,
        model = "gpt-4o",
        choices = new[] { new { index = 0, message = new { role = "assistant", content = answer }, finish_reason = "stop" } },
        usage = new { prompt_tokens = 111, completion_tokens = 22, total_tokens = 133 },
    });

    private static HttpClient Client(HttpMessageHandler handler) =>
        new(handler) { BaseAddress = new Uri("https://ai.example.test/") };

    private static IAIAssistantService Anthropic(IDispatcher dispatcher, CannedHandler handler) =>
        new AnthropicAIAssistantService(
            dispatcher, new AnthropicOptions { ApiKey = "k", FastModel = "fast-model" },
            NullLogger<AnthropicAIAssistantService>.Instance, Client(handler));

    private static IAIAssistantService Foundry(IDispatcher dispatcher, CannedHandler handler) =>
        new MicrosoftFoundryAIAssistantService(
            dispatcher, new MicrosoftFoundryOptions { ApiKey = "k", Endpoint = "https://ai.example.test", FastDeployment = "fast-dep" },
            NullLogger<MicrosoftFoundryAIAssistantService>.Instance, Client(handler));

    private static IAIAssistantService AzureOpenAI(IDispatcher dispatcher, CannedHandler handler) =>
        new AzureOpenAIAssistantService(
            dispatcher, new AzureOpenAIOptions { ApiKey = "k", Endpoint = "https://ai.example.test", Deployment = "gpt-dep" },
            NullLogger<AzureOpenAIAssistantService>.Instance, Client(handler));

    private static async Task AssertUsageSent(IDispatcher dispatcher, string provider, string model) =>
        await dispatcher.Received(1).Send(
            Arg.Is<RecordAiUsage>(c => c.Provider == provider && c.Model == model && c.Operation == "CheckCoverImage"
                && c.InputTokens == 111 && c.OutputTokens == 22),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Anthropic_ReturnsParsedVerdictAndRecordsUsage()
    {
        var dispatcher = Substitute.For<IDispatcher>();
        var handler = new CannedHandler(AnthropicJson(GoodAnswer));

        var result = await Anthropic(dispatcher, handler).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert");

        Assert.Equal(new CoverCheckResult(false, 85, "A different title."), result);
        await AssertUsageSent(dispatcher, "Anthropic", "fast-model");
        Assert.Contains(Photo, handler.RequestBody);
        Assert.Contains("Dune", handler.RequestBody);
        Assert.Contains("Frank Herbert", handler.RequestBody);
    }

    [Fact]
    public async Task Foundry_ReturnsParsedVerdictAndRecordsUsage()
    {
        var dispatcher = Substitute.For<IDispatcher>();

        var result = await Foundry(dispatcher, new CannedHandler(AnthropicJson(GoodAnswer))).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert");

        Assert.Equal(new CoverCheckResult(false, 85, "A different title."), result);
        await AssertUsageSent(dispatcher, "MicrosoftFoundry", "fast-dep");
    }

    [Fact]
    public async Task AzureOpenAI_ReturnsParsedVerdictAndRecordsUsage()
    {
        var dispatcher = Substitute.For<IDispatcher>();

        var result = await AzureOpenAI(dispatcher, new CannedHandler(OpenAiJson(GoodAnswer))).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert");

        Assert.Equal(new CoverCheckResult(false, 85, "A different title."), result);
        await AssertUsageSent(dispatcher, "AzureOpenAI", "gpt-dep");
    }

    [Fact]
    public async Task Anthropic_GarbageAnswer_ReturnsNullButStillRecordsUsage()
    {
        var dispatcher = Substitute.For<IDispatcher>();

        Assert.Null(await Anthropic(dispatcher, new CannedHandler(AnthropicJson("I cannot tell."))).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert"));

        await AssertUsageSent(dispatcher, "Anthropic", "fast-model");
    }

    [Fact]
    public async Task Foundry_GarbageAnswer_ReturnsNull()
    {
        Assert.Null(await Foundry(Substitute.For<IDispatcher>(), new CannedHandler(AnthropicJson("nope"))).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert"));
    }

    [Fact]
    public async Task AzureOpenAI_GarbageAnswer_ReturnsNull()
    {
        Assert.Null(await AzureOpenAI(Substitute.For<IDispatcher>(), new CannedHandler(OpenAiJson("nope"))).CheckCoverImageAsync(Photo, "Dune", "Frank Herbert"));
    }

    [Theory]
    [InlineData("""{"confidence": 90, "reason": "x"}""")]
    [InlineData("""{"is_this_book": "yes", "confidence": 90}""")]
    [InlineData("[]")]
    public void ParseCoverCheck_withoutABooleanVerdict_isNull(string answer) =>
        Assert.Null(SharedParsers.ParseCoverCheck(answer));

    [Fact]
    public void ParseCoverCheck_clampsConfidence_andToleratesCodeFencesAndAMissingReason()
    {
        var result = SharedParsers.ParseCoverCheck("```json\n{\"is_this_book\": true, \"confidence\": 250}\n```");

        Assert.Equal(new CoverCheckResult(true, 100, ""), result);
    }
}
