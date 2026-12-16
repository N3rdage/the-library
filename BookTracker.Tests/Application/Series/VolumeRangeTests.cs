using BookTracker.Application.Series;
using BookTracker.Data;

namespace BookTracker.Tests;

[Trait("Category", TestCategories.Unit)]
public class VolumeRangeTests
{
    [Theory]
    [InlineData("3", new[] { 3 })]
    [InlineData("1-5", new[] { 1, 2, 3, 4, 5 })]
    [InlineData("1 to 4", new[] { 1, 2, 3, 4 })]
    [InlineData("1 TO 3", new[] { 1, 2, 3 })]
    [InlineData("1–3", new[] { 1, 2, 3 })]
    [InlineData("1–3, 8, 10-12", new[] { 1, 2, 3, 8, 10, 11, 12 })]
    [InlineData("5, 2, 2, 3-4", new[] { 2, 3, 4, 5 })]
    [InlineData("1 to 10 except 7, 4", new[] { 1, 2, 3, 5, 6, 8, 9, 10 })]
    [InlineData("1-6 EXCEPT 2-4", new[] { 1, 5, 6 })]
    [InlineData("1-3 except 9", new[] { 1, 2, 3 })]
    public void Parse_acceptsTheDocumentedForms(string text, int[] expected) =>
        Assert.Equal(expected, VolumeRange.Parse(text));

    [Fact]
    public void Parse_allowsExactlyTheMaximum() =>
        Assert.Equal(VolumeRange.MaxVolumes, VolumeRange.Parse("1-500").Count);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("0-5")]
    [InlineData("-3")]
    [InlineData("5-1")]
    [InlineData("abc")]
    [InlineData("1-2-3")]
    [InlineData("1,,3")]
    [InlineData("1,")]
    [InlineData("1-5 except 1-5")]
    [InlineData("1-5 except")]
    [InlineData("1-5 except 2 except 3")]
    [InlineData("1-501")]
    [InlineData("1-99999999999")]
    [InlineData("1-300, 301-600")]
    public void Parse_refusesWithADomainRuleMessage(string? text)
    {
        var ex = Assert.Throws<DomainRuleException>(() => VolumeRange.Parse(text));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }
}
