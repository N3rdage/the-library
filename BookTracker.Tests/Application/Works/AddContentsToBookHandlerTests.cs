using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for AddContentsToBook against the SQL container.
[Trait("Category", TestCategories.Integration)]
public class AddContentsToBookHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> SeedBookAsync(params string[] workTitles)
    {
        await using var db = _factory.CreateDbContext();
        var author = Author.Create("Seed Author");
        var book = TestBooks.Book("Anthology");
        foreach (var title in workTitles) book.AttachWork(TestWorks.Work(title, author));
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book.Id;
    }

    private Task<ContentsSaveResult> AddAsync(int bookId, string? defaultAuthor, params ContentsLine[] lines) =>
        new AddContentsToBookHandler(_factory).HandleAsync(new AddContentsToBook(bookId, lines, defaultAuthor));

    private async Task<string[]> WorkTitlesInOrderAsync(int bookId)
    {
        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        return detail!.Works.Select(w => w.Title).ToArray();
    }

    [Fact]
    public async Task AddsWorks_afterTheExistingOnes_inLineOrder()
    {
        var bookId = await SeedBookAsync("Zebra");

        var result = await AddAsync(bookId, "Stephen King",
            new ContentsLine("Charlie", null), new ContentsLine("Alpha", null), new ContentsLine("Bravo", null));

        Assert.Equal(new ContentsSaveResult(3, 0), result);
        Assert.Equal(["Zebra", "Charlie", "Alpha", "Bravo"], await WorkTitlesInOrderAsync(bookId));
    }

    [Fact]
    public async Task SkipsATitleAlreadyOnTheBook_ignoringCaseAndSpacing()
    {
        var bookId = await SeedBookAsync("The Mist");

        var result = await AddAsync(bookId, "Stephen King",
            new ContentsLine("  the mist ", null), new ContentsLine("Apt Pupil", null));

        Assert.Equal(new ContentsSaveResult(1, 1), result);
        Assert.Equal(["The Mist", "Apt Pupil"], await WorkTitlesInOrderAsync(bookId));
    }

    [Fact]
    public async Task SkipsARepeatedTitleWithinTheBatch()
    {
        var bookId = await SeedBookAsync();

        var result = await AddAsync(bookId, "Stephen King",
            new ContentsLine("The Mist", null), new ContentsLine("THE MIST", null));

        Assert.Equal(new ContentsSaveResult(1, 1), result);
        Assert.Equal(["The Mist"], await WorkTitlesInOrderAsync(bookId));
    }

    [Fact]
    public async Task UsesTheDefaultAuthor_andALineAuthorOverridesIt()
    {
        var bookId = await SeedBookAsync();

        await AddAsync(bookId, "Stephen King",
            new ContentsLine("The Mist", null), new ContentsLine("Dracula's Guest", "Bram Stoker"));

        var detail = await new GetBookDetailHandler(_factory).HandleAsync(new GetBookDetail(bookId));
        Assert.Equal("Stephen King", detail!.Works.Single(w => w.Title == "The Mist").AuthorName);
        Assert.Equal("Bram Stoker", detail.Works.Single(w => w.Title == "Dracula's Guest").AuthorName);
    }

    [Fact]
    public async Task ReusesAnExistingAuthor_ratherThanCreatingADuplicate()
    {
        var bookId = await SeedBookAsync("Seeded");   // creates "Seed Author"

        await AddAsync(bookId, null, new ContentsLine("New Story", "seed author"));

        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.Authors.CountAsync(a => a.Name == "Seed Author"));
        Assert.Equal(1, await db.Authors.CountAsync());
    }

    [Fact]
    public async Task ALineWithNoAuthorAndNoDefault_throwsNamingTheLine()
    {
        var bookId = await SeedBookAsync();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            AddAsync(bookId, "  ", new ContentsLine("The Mist", null)));

        Assert.Contains("\"The Mist\" needs an author", ex.Message);
        Assert.Empty(await WorkTitlesInOrderAsync(bookId));
    }

    [Fact]
    public async Task ATitleLongerThanTheLimit_throws()
    {
        var bookId = await SeedBookAsync();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            AddAsync(bookId, "A", new ContentsLine(new string('x', 301), null)));

        Assert.Contains("300", ex.Message);
    }

    [Fact]
    public async Task NoLines_throws()
    {
        var bookId = await SeedBookAsync();

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => AddAsync(bookId, "A"));

        Assert.Equal("Paste or type at least one line.", ex.Message);
    }

    [Fact]
    public async Task EveryLineAlreadyOnTheBook_addsNothing_andNeedsNoAuthor()
    {
        var bookId = await SeedBookAsync("The Mist");

        var result = await AddAsync(bookId, null, new ContentsLine("The Mist", null));

        Assert.Equal(new ContentsSaveResult(0, 1), result);
    }

    [Fact]
    public async Task BookGone_returnsNothingAdded()
    {
        var result = await AddAsync(424242, "A", new ContentsLine("The Mist", null));

        Assert.Equal(new ContentsSaveResult(0, 0), result);
    }
}
