using BookTracker.Application.Authors;
using BookTracker.Data.Models;

namespace BookTracker.Tests;

// Integration tests for DeleteAuthor: only an author nothing refers to goes.
[Trait("Category", TestCategories.Integration)]
public class DeleteAuthorHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private Task<AuthorAdminResult> Delete(int id) =>
        new DeleteAuthorHandler(_factory).HandleAsync(new DeleteAuthor(id));

    private async Task<int> SeedAuthorCreditedAs(AuthorRole role)
    {
        using var db = _factory.CreateDbContext();
        var author = Author.Create("Credited Person");
        db.Authors.Add(author);
        db.Books.Add(TestBooks.Book("Some Book", works:
            [TestWorks.Work("Some Work", authorships: [TestWorks.Authorship(author, role: role)])]));
        await db.SaveChangesAsync();
        return author.Id;
    }

    [Fact]
    public async Task RefusesWhenCreditedAsAuthor()
    {
        var id = await SeedAuthorCreditedAs(AuthorRole.Author);

        var result = await Delete(id);

        Assert.False(result.Success);
        Assert.Contains("credited on 1 work", result.ErrorMessage);
        using var db = _factory.CreateDbContext();
        Assert.True(db.Authors.Any(a => a.Id == id));
    }

    [Fact]
    public async Task RefusesWhenCreditedOnlyInANonAuthorRole()
    {
        var id = await SeedAuthorCreditedAs(AuthorRole.Editor);

        var result = await Delete(id);

        Assert.False(result.Success);
        Assert.Contains("credited on 1 work", result.ErrorMessage);
        using var db = _factory.CreateDbContext();
        Assert.True(db.Authors.Any(a => a.Id == id));
    }

    [Fact]
    public async Task RefusesWhenAPenNameIsLinkedToIt()
    {
        int kingId;
        using (var db = _factory.CreateDbContext())
        {
            var king = Author.Create("Stephen King");
            db.Authors.AddRange(king, TestAuthors.Alias("Richard Bachman", of: king));
            await db.SaveChangesAsync();
            kingId = king.Id;
        }

        var result = await Delete(kingId);

        Assert.False(result.Success);
        Assert.Contains("1 pen name linked to it", result.ErrorMessage);
        Assert.Contains("Unlink them first", result.ErrorMessage);
        using var verify = _factory.CreateDbContext();
        Assert.Equal(2, verify.Authors.Count());
    }

    [Fact]
    public async Task DeletesAnUnusedAuthor()
    {
        int id;
        using (var db = _factory.CreateDbContext())
        {
            var author = Author.Create("Typo Name");
            db.Authors.Add(author);
            await db.SaveChangesAsync();
            id = author.Id;
        }

        var result = await Delete(id);

        Assert.True(result.Success);
        using var verify = _factory.CreateDbContext();
        Assert.False(verify.Authors.Any(a => a.Id == id));
    }

    [Fact]
    public async Task SweepsDismissalsNamingTheDeletedAuthor()
    {
        int id;
        using (var db = _factory.CreateDbContext())
        {
            var author = Author.Create("Typo Name");
            var other = Author.Create("Other Name");
            db.Authors.AddRange(author, other);
            await db.SaveChangesAsync();
            id = author.Id;
            db.IgnoredDuplicates.Add(new IgnoredDuplicate
            {
                EntityType = DuplicateEntityType.Author,
                LowerId = Math.Min(id, other.Id),
                HigherId = Math.Max(id, other.Id)
            });
            db.IgnoredDuplicates.Add(new IgnoredDuplicate
            {
                EntityType = DuplicateEntityType.Work,
                LowerId = id,
                HigherId = id + 1
            });
            await db.SaveChangesAsync();
        }

        var result = await Delete(id);

        Assert.True(result.Success);
        using var verify = _factory.CreateDbContext();
        var remaining = Assert.Single(verify.IgnoredDuplicates);
        Assert.Equal(DuplicateEntityType.Work, remaining.EntityType);
    }

    [Fact]
    public async Task MissingAuthor_IsNoOp()
    {
        var result = await Delete(999_999);

        Assert.False(result.Success);
        Assert.Null(result.SuccessMessage);
        Assert.Null(result.ErrorMessage);
    }
}
