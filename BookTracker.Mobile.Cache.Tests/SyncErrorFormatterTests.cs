using BookTracker.Mobile.Cache.Presentation;

namespace BookTracker.Mobile.Cache.Tests;

[Trait("Category", "Unit")]
public class SyncErrorFormatterTests
{
    private static Exception Thrown(Exception ex)
    {
        try { throw ex; }
        catch (Exception caught) { return caught; }
    }

    [Fact]
    public void Describe_ShowsTypeMessageAndTopFrame()
    {
        var text = SyncErrorFormatter.Describe(Thrown(new InvalidOperationException("boom")));

        var lines = text.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("InvalidOperationException: boom", lines[0]);
        Assert.StartsWith("→ at ", lines[1]);
        Assert.Contains(nameof(Thrown), lines[1]);
    }

    [Fact]
    public void Describe_WithoutStack_SaysSo()
    {
        var text = SyncErrorFormatter.Describe(new InvalidOperationException("boom"));

        Assert.EndsWith("→ (no stack)", text);
    }

    [Fact]
    public void Describe_UnwrapsToTheInnermostException()
    {
        var innermost = new FormatException("bad value");
        var middle = new InvalidOperationException("middle", innermost);
        var outer = new AggregateException("outer", middle);

        var text = SyncErrorFormatter.Describe(outer);

        Assert.Contains("AggregateException:", text);
        Assert.Contains("Inner: FormatException: bad value", text);
        Assert.DoesNotContain("Inner: InvalidOperationException", text);
    }

    [Fact]
    public void Describe_WithoutInner_HasNoInnerLine()
    {
        var text = SyncErrorFormatter.Describe(new InvalidOperationException("boom"));

        Assert.DoesNotContain("Inner:", text);
    }
}
