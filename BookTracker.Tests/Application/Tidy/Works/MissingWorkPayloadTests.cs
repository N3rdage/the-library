using BookTracker.Application.Tidy.Works;

namespace BookTracker.Tests.Application.Tidy.Works;

[Trait("Category", TestCategories.Unit)]
public class MissingWorkPayloadTests
{
    [Fact]
    public void Serialize_isCompact_inFixedOrder_andRoundTrips()
    {
        var json = MissingWorkPayload.Serialize(new MissingWorkPayload(" The Mist ", [" Stephen King ", "", "Stephen King"], 1980));

        Assert.Equal("""{"title":"The Mist","authors":["Stephen King"],"year":1980}""", json);
        var parsed = MissingWorkPayload.Parse(json)!;
        Assert.Equal(("The Mist", 1980), (parsed.Title, parsed.Year));
        Assert.Equal(["Stephen King"], parsed.Authors);
    }

    [Fact]
    public void Serialize_noYear_writesNull_theSameEachTime()
    {
        var payload = new MissingWorkPayload("Gramma", [], null);

        Assert.Equal("""{"title":"Gramma","authors":[],"year":null}""", MissingWorkPayload.Serialize(payload));
        Assert.Equal(MissingWorkPayload.Serialize(payload), MissingWorkPayload.Serialize(payload));
    }

    [Fact]
    public void Serialize_anAdd_isByteForByteTheOriginalShape()
    {
        var json = MissingWorkPayload.Serialize(new MissingWorkPayload("Nona", ["Stephen King"], 1978));

        Assert.Equal("""{"title":"Nona","authors":["Stephen King"],"year":1978}""", json);
    }

    [Fact]
    public void Serialize_aCorrection_roundTripsItsTarget()
    {
        var json = MissingWorkPayload.Serialize(new MissingWorkPayload("The Mist", ["Stephen King"], null, 5, " Teh Mist "));

        Assert.Equal("""{"title":"The Mist","authors":["Stephen King"],"year":null,"correctsWorkId":5,"correctsTitle":"Teh Mist"}""", json);
        var parsed = MissingWorkPayload.Parse(json)!;
        Assert.Equal((5, "Teh Mist"), (parsed.CorrectsWorkId, parsed.CorrectsTitle));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"title":"  ","authors":[]}""")]
    [InlineData("""{"title":"A"}""")]
    public void Parse_badInput_isNull(string json) => Assert.Null(MissingWorkPayload.Parse(json));

    [Fact]
    public void SubjectKey_isStablePerNormalisedTitle_andReadsBackTheBook()
    {
        var key = MissingWorksSubject.Key(42, "The Mist");

        Assert.Equal(MissingWorksSubject.Key(42, "  mist! "), key);
        Assert.NotEqual(MissingWorksSubject.Key(42, "Gramma"), key);
        Assert.Matches(@"^book:42:work:[0-9a-f]{16}$", key);
        Assert.True(MissingWorksSubject.TryParseBookId(key, out var id));
        Assert.Equal(42, id);
    }

    [Theory]
    [InlineData("genre:4")]
    [InlineData("book:x:work:abc")]
    [InlineData("")]
    public void TryParseBookId_otherSubjects_fail(string key) => Assert.False(MissingWorksSubject.TryParseBookId(key, out _));
}
