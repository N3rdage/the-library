using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

[Trait("Category", TestCategories.Unit)]
public class SynopsisLookupPayloadTests
{
    [Fact]
    public void Serialize_isDeterministic_inFixedOrder() =>
        Assert.Equal("""{"workId":4,"text":"A story.","source":"Trove"}""",
            SynopsisLookupPayload.Serialize(new SynopsisLookupPayload(4, " A story. ", SynopsisSource.Trove)));

    [Fact]
    public void Parse_roundTrips()
    {
        var payload = new SynopsisLookupPayload(4, "A story.", SynopsisSource.OpenLibrary);

        Assert.Equal(payload, SynopsisLookupPayload.Parse(SynopsisLookupPayload.Serialize(payload)));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"workId":4,"text":" ","source":"Trove"}""")]
    [InlineData("""{"workId":4,"text":"x","source":"Manual"}""")]
    [InlineData("""{"workId":4,"text":"x","source":"None"}""")]
    [InlineData("""{"workId":4,"text":"x","source":"Nope"}""")]
    public void Parse_unusable_isNull(string json) => Assert.Null(SynopsisLookupPayload.Parse(json));

    [Fact]
    public void Subject_roundTripsTheWorkId()
    {
        Assert.Equal("work:12", SynopsisLookupSubject.Key(12));
        Assert.True(SynopsisLookupSubject.TryParseWorkId("work:12", out var id));
        Assert.Equal(12, id);
        Assert.False(SynopsisLookupSubject.TryParseWorkId("book:12", out _));
        Assert.False(SynopsisLookupSubject.TryParseWorkId("work:x", out _));
    }
}
