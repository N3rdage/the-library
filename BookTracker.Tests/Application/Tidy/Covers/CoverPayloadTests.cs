using BookTracker.Application.Tidy.Covers;

namespace BookTracker.Tests.Application.Tidy.Covers;

[Trait("Category", TestCategories.Unit)]
public class CoverPayloadTests
{
    [Fact]
    public void Serialize_isDeterministic_inFixedOrder()
    {
        Assert.Equal("""{"editionId":12,"url":"https://x.test/a.jpg"}""",
            CoverPayload.Serialize(new CoverPayload(12, " https://x.test/a.jpg ")));
    }

    [Fact]
    public void Serialize_noUrl_writesNull()
    {
        Assert.Equal("""{"editionId":12,"url":null}""", CoverPayload.Serialize(new CoverPayload(12, null)));
        Assert.Equal("""{"editionId":12,"url":null}""", CoverPayload.Serialize(new CoverPayload(12, "  ")));
    }

    [Fact]
    public void Parse_roundTrips()
    {
        var payload = new CoverPayload(5, "https://x.test/b.jpg");

        Assert.Equal(payload, CoverPayload.Parse(CoverPayload.Serialize(payload)));
        Assert.Equal(new CoverPayload(5, null), CoverPayload.Parse("""{"editionId":5,"url":null}"""));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"editionId":"x"}""")]
    public void Parse_unreadable_isNull(string json) => Assert.Null(CoverPayload.Parse(json));

    [Fact]
    public void Subject_roundTrips()
    {
        Assert.Equal("edition:12", CoverSubject.Key(12));
        Assert.True(CoverSubject.TryParseEditionId("edition:12", out var id));
        Assert.Equal(12, id);
        Assert.False(CoverSubject.TryParseEditionId("book:12", out _));
        Assert.False(CoverSubject.TryParseEditionId("edition:x", out _));
    }
}
