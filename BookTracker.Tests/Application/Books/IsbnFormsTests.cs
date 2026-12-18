using BookTracker.Application.Books;

namespace BookTracker.Tests;

// Unit tests for the written forms of one ISBN.
[Trait("Category", TestCategories.Unit)]
public class IsbnFormsTests
{
    [Theory]
    [InlineData("0-306-40615-2", "0306406152", "9780306406157")]
    [InlineData("978-0-306-40615-7", "9780306406157", "0306406152")]
    [InlineData("0 8044 2957 x", "080442957X", "9780804429573")]
    [InlineData("9780804429573", "9780804429573", "080442957X")]
    public void Variants_holdTheNormalisedFormAndItsOtherLength(string isbn, string normalised, string other) =>
        Assert.Equal([normalised, other], IsbnForms.Variants(isbn));

    [Fact]
    public void Variants_ofAn979Isbn_areItselfOnly() =>
        Assert.Equal(["9791234567896"], IsbnForms.Variants("979-1-234-56789-6"));

    [Theory]
    [InlineData("0306406152")]
    [InlineData("978-0-306-40615-7")]
    public void Key_isTheIsbn13ForEitherForm(string isbn) =>
        Assert.Equal("9780306406157", IsbnForms.Key(isbn));
}
