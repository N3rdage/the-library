using System.Net;
using System.Text;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Works;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Assistant;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BookTracker.Tests.Services;

// The Add book assistant's loop against canned Anthropic responses: tools run
// and feed back, proposals are checked against their sources, and the cap holds.
[Trait("Category", TestCategories.Unit)]
public class AnthropicAddBookAssistantTests
{
    private static readonly string Photo = Convert.ToBase64String(Encoding.UTF8.GetBytes("first photo bytes"));
    private static readonly string SecondPhoto = Convert.ToBase64String(Encoding.UTF8.GetBytes("second photo bytes"));

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();

    // Answers each request with the next canned response; the last repeats.
    private sealed class ScriptedHandler(params string[] responses) : HttpMessageHandler
    {
        private int _next;
        public List<string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBodies.Add(await request.Content!.ReadAsStringAsync(ct));
            var json = responses[Math.Min(_next++, responses.Length - 1)];
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static string Response(params object[] content) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "test-model",
        content,
        stop_reason = content.Any(c => c.GetType().GetProperty("type")!.GetValue(c) is "tool_use") ? "tool_use" : "end_turn",
        usage = new { input_tokens = 100, output_tokens = 10 },
    });

    private static object Text(string text) => new { type = "text", text };
    private static object ToolUse(string id, string name, object input) => new { type = "tool_use", id, name, input };

    private static object Change(string field, string value, object? source) => new { field, value, source };

    private (AnthropicAddBookAssistant Assistant, ScriptedHandler Handler) Create(params string[] responses)
    {
        var handler = new ScriptedHandler(responses);
        var assistant = new AnthropicAddBookAssistant(
            _dispatcher, _lookup, new AnthropicOptions { ApiKey = "k", FastModel = "fast-model" },
            NullLogger<AnthropicAddBookAssistant>.Instance,
            new HttpClient(handler) { BaseAddress = new Uri("https://ai.example.test/") });
        return (assistant, handler);
    }

    private static AddBookAssistantTurn Turn(IReadOnlyList<string>? photos = null, AddBookAssistantTranscript? transcript = null) =>
        new("What is this book?", photos ?? [Photo], new AddBookDraft(Title: "Dun"), transcript);

    private void CatalogueFinds(string title) =>
        _lookup.SearchEditionsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult(
                [new BookSearchCandidate("/works/OL1W", title, "Frank Herbert", 1965, 1, null, null, EditionKey: "/books/OL2M", Isbn: "9780441013593")],
                ["Open Library"], []));

    private static TranscriptBlock LastToolResult(AddBookAssistantReply reply) =>
        reply.Transcript.Messages.SelectMany(m => m.Blocks).Last(b => b.Kind == TranscriptBlock.ToolResultKind);

    [Fact]
    public async Task CatalogueResultFeedsBack_AndSourcedProposalsAreAccepted()
    {
        CatalogueFinds("Dune");
        var (assistant, handler) = Create(
            Response(ToolUse("t1", "search_catalogues", new { title = "Dune" })),
            Response(ToolUse("t2", "propose_fields", new
            {
                changes = new[]
                {
                    Change("title", "Dune", new { kind = "catalogue", resultId = "r1" }),
                    Change("publisher", "Ace", new { kind = "photo", photo = 1 }),
                    Change("notes", "Gift from Sam", new { kind = "asked" }),
                },
            })),
            Response(Text("I filled in three fields.")));

        var reply = await assistant.RunTurnAsync(Turn());

        Assert.Equal("I filled in three fields.", reply.Reply);
        Assert.Equal(["title", "publisher", "notes"], reply.Changes.Select(c => c.Field));
        Assert.Equal(new FieldSource("catalogue", ResultId: "r1"), reply.Changes[0].Source);
        Assert.Equal(new FieldSource("photo", Photo: 1), reply.Changes[1].Source);
        var searchResult = reply.Transcript.Messages.SelectMany(m => m.Blocks).First(b => b.Kind == TranscriptBlock.ToolResultKind);
        Assert.Contains("\"id\":\"r1\"", searchResult.Text);
        Assert.Contains("\"name\":\"propose_fields\"", handler.RequestBodies[0]);
        Assert.Contains("\"tool_use_id\":\"t1\"", handler.RequestBodies[1]);
        Assert.Contains("9780441013593", handler.RequestBodies[1]);
        Assert.Equal(["r1"], reply.Transcript.CatalogueResultIds);
        Assert.Equal(3, assistant.CallCount);
        await _dispatcher.Received(3).Send(
            Arg.Is<RecordAiUsage>(c => c.Provider == "Anthropic" && c.Model == "fast-model" && c.Operation == "AddBookAssistant"
                && c.InputTokens == 100 && c.OutputTokens == 10),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnsourcedOrMiscitedProposals_AreRefusedAsToolErrors()
    {
        var (assistant, handler) = Create(
            Response(ToolUse("t1", "propose_fields", new
            {
                changes = new[]
                {
                    Change("title", "Dune", null),
                    Change("publisher", "Ace", new { kind = "photo", photo = 2 }),
                    Change("isbn", "9780441013593", new { kind = "catalogue", resultId = "r1" }),
                    Change("colour", "blue", new { kind = "asked" }),
                    Change("subtitle", "A novel", new { kind = "memory" }),
                },
            })),
            Response(Text("Sorry.")));

        var reply = await assistant.RunTurnAsync(Turn());

        Assert.Empty(reply.Changes);
        var result = LastToolResult(reply);
        Assert.True(result.IsError);
        Assert.Contains("title: no source", result.Text);
        Assert.Contains("photo 2 is not one of the 1 photos", result.Text);
        Assert.Contains("result 'r1' was not returned", result.Text);
        Assert.Contains("colour: unknown field", result.Text);
        Assert.Contains("subtitle: the source kind", result.Text);
        Assert.Contains("\"is_error\":true", handler.RequestBodies[1]);
    }

    [Fact]
    public async Task UnknownTool_IsRefusedAndNothingRuns()
    {
        var (assistant, _) = Create(
            Response(ToolUse("t1", "delete_book", new { bookId = 1 })),
            Response(Text("I can't do that.")));

        var reply = await assistant.RunTurnAsync(Turn());

        var result = LastToolResult(reply);
        Assert.True(result.IsError);
        Assert.Contains("Unknown tool 'delete_book'", result.Text);
        Assert.Empty(_lookup.ReceivedCalls());
        await _dispatcher.DidNotReceive().Query(Arg.Any<FindOwnedWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Factory_GivesAnAssistantOnlyWhenAnthropicIsConfigured()
    {
        AddBookAssistantFactory Factory(string key) => new(_dispatcher, _lookup,
            Options.Create(new AIOptions { Anthropic = new AnthropicOptions { ApiKey = key } }), NullLoggerFactory.Instance);

        Assert.Null(Factory("").Create());
        Assert.IsType<AnthropicAddBookAssistant>(Factory("k").Create());
    }

    [Fact]
    public async Task StopsAfterSixToolCalls()
    {
        CatalogueFinds("Dune");
        var (assistant, _) = Create(Response(ToolUse("t", "search_catalogues", new { title = "Dune" })));

        var reply = await assistant.RunTurnAsync(Turn());

        Assert.Equal(AnthropicAddBookAssistant.MaxToolCallsPerTurn, assistant.CallCount);
        Assert.Equal(6, _lookup.ReceivedCalls().Count());
        Assert.Equal(AnthropicAddBookAssistant.ToolLimitReply, reply.Reply);
    }

    [Fact]
    public async Task CallsPastTheCapInOneResponse_AreAnsweredNotRun()
    {
        CatalogueFinds("Dune");
        var (assistant, _) = Create(
            Response(Enumerable.Range(1, 4).Select(n => ToolUse($"a{n}", "search_catalogues", new { title = "Dune" })).ToArray()),
            Response(Enumerable.Range(1, 4).Select(n => ToolUse($"b{n}", "search_catalogues", new { title = "Dune" })).ToArray()));

        var reply = await assistant.RunTurnAsync(Turn());

        var results = reply.Transcript.Messages.SelectMany(m => m.Blocks)
            .Where(b => b.Kind == TranscriptBlock.ToolResultKind).ToList();
        Assert.Equal(8, results.Count);
        Assert.All(results.Take(6), r => Assert.False(r.IsError));
        Assert.All(results.Skip(6), r =>
        {
            Assert.True(r.IsError);
            Assert.Contains("Not run", r.Text);
        });
        Assert.Equal(["b3", "b4"], results.Skip(6).Select(r => r.ToolUseId));
        Assert.Equal(6, _lookup.ReceivedCalls().Count());
        Assert.Equal(2, assistant.CallCount);
        Assert.Equal(AnthropicAddBookAssistant.ToolLimitReply, reply.Reply);
    }

    [Fact]
    public async Task AResponseWithNeitherTextNorToolCall_GetsAFixedReply()
    {
        var (assistant, _) = Create(Response());

        var reply = await assistant.RunTurnAsync(Turn());

        Assert.Equal(AnthropicAddBookAssistant.EmptyReply, reply.Reply);
        Assert.Empty(reply.Changes);
    }

    [Fact]
    public async Task Transcript_HoldsNoImages_RoundTrips_AndPhotosAreRebuiltEachTurn()
    {
        var (assistant, handler) = Create(Response(Text("Which edition is it?")));

        var first = await assistant.RunTurnAsync(Turn([Photo]));
        var json = JsonSerializer.Serialize(first.Transcript);
        var restored = JsonSerializer.Deserialize<AddBookAssistantTranscript>(json)!;

        Assert.DoesNotContain(Photo, json);
        Assert.Contains("[photo 1]", json);
        Assert.Equal(json, JsonSerializer.Serialize(restored));

        await assistant.RunTurnAsync(Turn([SecondPhoto], restored));

        var secondRequest = handler.RequestBodies[1];
        Assert.Contains(SecondPhoto, secondRequest);
        Assert.DoesNotContain(Photo, secondRequest);
        Assert.Contains("Which edition is it?", secondRequest);
        Assert.Contains("The form as it stands", secondRequest);
    }
}
