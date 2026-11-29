using BookTracker.Application.Authors;

namespace BookTracker.Tests.Application.Authors;

[Trait("Category", TestCategories.Unit)]
public class AuthorNameFormsTests
{
    [Theory]
    [InlineData("Stephen King", "King")]
    [InlineData("King, Stephen", "King")]
    [InlineData("Pratchett, Terry, 1948-", "Pratchett")]
    [InlineData("Terry Pratchett", "Pratchett")]
    [InlineData("J. R. R. Tolkien", "Tolkien")]
    [InlineData("Plato", "Plato")]
    public void Surname_isThePartBeforeACommaElseTheLastWord(string name, string expected) =>
        Assert.Equal(expected, AuthorNameForms.Surname(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("J. R.")]
    public void Surname_withNoUsableWord_isNull(string? name) =>
        Assert.Null(AuthorNameForms.Surname(name));

    [Theory]
    [InlineData("King, Stephen", "Stephen King")]
    [InlineData("Pratchett, Terry, 1948-", "Terry Pratchett")]
    [InlineData("Pratchett, Terry, 1948-2015", "Terry Pratchett")]
    [InlineData("King,Stephen", "Stephen King")]
    [InlineData("Stephen King", "Stephen King")]
    [InlineData("King, 1947-", "King")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void DisplayOrder_putsTheGivenNameFirstAndDropsDates(string? name, string expected) =>
        Assert.Equal(expected, AuthorNameForms.DisplayOrder(name));
}
