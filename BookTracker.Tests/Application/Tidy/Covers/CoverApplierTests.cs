using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Covers;

// Integration tests for the Cover applier against the real database.
[Trait("Category", TestCategories.Integration)]
public class CoverApplierTests
{
    private const string Old = "https://p.test/placeholder.jpg";
    private const string New = "https://c.test/new.jpg";

    private readonly TestDbContextFactory _factory = new();
    private readonly CoverApplier _applier;

    public CoverApplierTests() => _applier = new CoverApplier(TestDispatcher.For(_factory));

    private sealed record Seeded(int BookId, int EditionId);

    private async Task<Seeded> SeedAsync(string? editionCover, string? bookCover, bool userSupplied = false)
    {
        await using var db = _factory.CreateDbContext();
        var edition = TestEditions.Edition(coverUrl: editionCover, isUserSupplied: userSupplied);
        var book = TestBooks.Book("Dune", coverUrl: bookCover, editions: [edition]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return new Seeded(book.Id, edition.Id);
    }

    private Task ApplyAsync(int editionId, string? url, string? subject = null, int? payloadEditionId = null) =>
        _applier.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.Cover, subject ?? CoverSubject.Key(editionId),
                CoverPayload.Serialize(new CoverPayload(payloadEditionId ?? editionId, url))),
            CancellationToken.None);

    private async Task<(string? Edition, bool UserSupplied, string? Book)> LoadAsync(Seeded s)
    {
        await using var db = _factory.CreateDbContext();
        var edition = await db.Editions.AsNoTracking().SingleAsync(e => e.Id == s.EditionId);
        var book = await db.Books.AsNoTracking().SingleAsync(b => b.Id == s.BookId);
        return (edition.CoverUrl, edition.IsUserSupplied, book.DefaultCoverArtUrl);
    }

    [Fact]
    public void Kind_isCover() => Assert.Equal(TidyProposalKind.Cover, _applier.Kind);

    [Fact]
    public async Task Apply_setsTheEditionCover_notUserSupplied()
    {
        var s = await SeedAsync(null, "https://c.test/other.jpg");

        await ApplyAsync(s.EditionId, New);

        var after = await LoadAsync(s);
        Assert.Equal((New, false), (after.Edition, after.UserSupplied));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData(Old)]
    public async Task Apply_setsTheBookDefault_whenEmptyOrTheEditionsOldCover(string? bookCover)
    {
        var s = await SeedAsync(Old, bookCover);

        await ApplyAsync(s.EditionId, New);

        Assert.Equal(New, (await LoadAsync(s)).Book);
    }

    [Fact]
    public async Task Apply_leavesADifferentBookDefault()
    {
        var s = await SeedAsync(Old, "https://c.test/chosen.jpg");

        await ApplyAsync(s.EditionId, New);

        var after = await LoadAsync(s);
        Assert.Equal(New, after.Edition);
        Assert.Equal("https://c.test/chosen.jpg", after.Book);
    }

    [Fact]
    public async Task Apply_nullUrl_changesNothing()
    {
        var s = await SeedAsync(Old, null);

        await ApplyAsync(s.EditionId, null);

        Assert.Equal((Old, false, (string?)null), await LoadAsync(s));
    }

    [Fact]
    public async Task Apply_alreadyOnTheUrl_isANoOp()
    {
        var s = await SeedAsync(New, null);

        await ApplyAsync(s.EditionId, New);
        await ApplyAsync(s.EditionId, New);

        Assert.Equal((New, false, (string?)null), await LoadAsync(s));
    }

    [Fact]
    public async Task Apply_userSupplied_refusesAndChangesNothing()
    {
        var s = await SeedAsync("https://c.test/mine.jpg", null, userSupplied: true);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(s.EditionId, New));

        Assert.Equal("This edition now has a cover of your own, so the proposal was not applied.", ex.Message);
        Assert.Equal(("https://c.test/mine.jpg", true, (string?)null), await LoadAsync(s));
    }

    [Fact]
    public async Task Apply_goneEdition_isNotFound()
    {
        var s = await SeedAsync(null, null);

        await Assert.ThrowsAsync<NotFoundException>(() => ApplyAsync(s.EditionId + 100, New));
    }

    [Fact]
    public async Task Apply_subjectOrPayloadMismatch_isADomainRuleError()
    {
        var s = await SeedAsync(null, null);

        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(s.EditionId, New, subject: "book:1"));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(s.EditionId, New, payloadEditionId: s.EditionId + 1));
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _applier.ApplyAsync(
                new TidyProposalToApply(1, TidyProposalKind.Cover, CoverSubject.Key(s.EditionId), "nonsense"),
                CancellationToken.None));
        Assert.Equal(((string?)null, false, (string?)null), await LoadAsync(s));
    }
}
