using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Tidy.Genres;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Integration tests against the real database: the read model with its alias
// roll-up, the applier, the waiting-proposal query, and a rejected removal
// staying rejected on the next run.
[Trait("Category", TestCategories.Integration)]
public class AuthorGenreSpreadIntegrationTests
{
    private static readonly DateTime Started = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly TestDbContextFactory _factory = new();

    private sealed record Seeded(int[] BookIds, int[] WorkIds, int Mystery, int Procedural);

    // Three single-work books by one author, the third under a pen name, each
    // carrying Police Procedural (a sub-genre of Mystery).
    private async Task<Seeded> SeedAsync()
    {
        await using var db = _factory.CreateDbContext();
        var mystery = Genre.Create("Mystery");
        var procedural = Genre.Create("Police Procedural", mystery);
        var real = Author.Create("Anne Quill");
        var pen = Author.Create("A. Q. Penn");
        pen.MarkAliasOf(real);
        var works = new[]
        {
            TestWorks.Work("Work A", real, genres: [procedural]),
            TestWorks.Work("Work B", real, genres: [mystery, procedural]),
            TestWorks.Work("Work C", pen, genres: [procedural]),
        };
        var books = works.Select((w, i) => TestBooks.Book($"Book {i}", works: [w])).ToArray();
        db.Books.AddRange(books);
        await db.SaveChangesAsync();
        return new Seeded([.. books.Select(b => b.Id)], [.. works.Select(w => w.Id)], mystery.Id, procedural.Id);
    }

    private async Task<int> SeedRunAsync()
    {
        await using var db = _factory.CreateDbContext();
        var run = new TidyRun(TidyProposalKind.AuthorGenreSpread, Started, 2.00m, bookLimit: 50);
        db.TidyRuns.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    [Fact]
    public async Task TheRead_rollsAnAliasUpToItsCanonicalAuthor()
    {
        var s = await SeedAsync();
        var rows = await new GetAuthorWorkGenresHandler(_factory).HandleAsync(new GetAuthorWorkGenres());

        Assert.Equal(3, rows.Count);
        Assert.Single(rows.Select(r => r.AuthorId).Distinct());
        Assert.All(rows, r => Assert.Equal("Anne Quill", r.AuthorName));

        var taxonomy = BookGenreRules.Index(await new GetTidyGenreTaxonomyHandler(_factory).HandleAsync(new GetTidyGenreTaxonomy()));
        Assert.Equal(s.WorkIds.Order(), AuthorGenreSpreadRules.Find(rows, taxonomy).Select(f => f.WorkId).Order());
    }

    [Fact]
    public async Task Apply_removesTheGenreFromThatWorkOnly_andTwiceChangesNothing()
    {
        var s = await SeedAsync();
        var applier = new AuthorGenreSpreadApplier(TestDispatcher.For(_factory));
        var proposal = new TidyProposalToApply(
            1, TidyProposalKind.AuthorGenreSpread,
            AuthorGenreSpreadSubject.Key(s.BookIds[1], s.WorkIds[1], s.Procedural),
            new AuthorGenreSpreadPayload(s.BookIds[1], s.WorkIds[1], s.Procedural).Serialize());

        await applier.ApplyAsync(proposal, CancellationToken.None);
        await applier.ApplyAsync(proposal, CancellationToken.None);

        await using var db = _factory.CreateDbContext();
        var works = await db.Works.AsNoTracking().Include(w => w.Genres).ToDictionaryAsync(w => w.Id);
        Assert.Equal([s.Mystery], works[s.WorkIds[1]].Genres.Select(g => g.Id));
        Assert.Equal([s.Procedural], works[s.WorkIds[0]].Genres.Select(g => g.Id));
    }

    [Fact]
    public async Task Apply_aWorkNoLongerInTheBook_isRefused()
    {
        var s = await SeedAsync();
        var applier = new AuthorGenreSpreadApplier(TestDispatcher.For(_factory));
        var payload = new AuthorGenreSpreadPayload(s.BookIds[0], s.WorkIds[1], s.Procedural).Serialize();

        await Assert.ThrowsAsync<DomainRuleException>(() => applier.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.AuthorGenreSpread, "book:1:work:2:genre:3", payload), CancellationToken.None));
    }

    [Fact]
    public async Task ARejectedRemoval_doesNotComeBackOnTheNextRun()
    {
        await SeedAsync();
        var runId = await SeedRunAsync();
        var dispatcher = TestDispatcher.For(_factory);

        async Task<int> RunOnceAsync()
        {
            var strategy = new AuthorGenreSpreadTidyStrategy(dispatcher);
            var proposals = new List<NewTidyProposal>();
            foreach (var id in await strategy.GetBookIdsAsync(CancellationToken.None))
                proposals.AddRange(await strategy.ExamineAsync(id, CancellationToken.None));
            return await new RecordTidyProposalsHandler(_factory).HandleAsync(new RecordTidyProposals(runId, proposals));
        }

        Assert.Equal(3, await RunOnceAsync());
        await using (var db = _factory.CreateDbContext())
        {
            var ids = await db.TidyProposals.AsNoTracking().Select(p => p.Id).ToListAsync();
            foreach (var id in ids)
                await new RejectTidyProposalHandler(_factory).HandleAsync(new RejectTidyProposal(id));
        }

        Assert.Equal(0, await RunOnceAsync());
        Assert.Empty(await new AuthorGenreSpreadTidyStrategy(dispatcher).GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TheSubjectKeysQuery_returnsEveryStateOfThatKindOnly()
    {
        var s = await SeedAsync();
        var runId = await SeedRunAsync();
        var spreadKey = AuthorGenreSpreadSubject.Key(s.BookIds[0], s.WorkIds[0], s.Procedural);
        var rejectedKey = AuthorGenreSpreadSubject.Key(s.BookIds[1], s.WorkIds[1], s.Procedural);
        await new RecordTidyProposalsHandler(_factory).HandleAsync(new RecordTidyProposals(runId,
        [
            new NewTidyProposal(TidyProposalKind.AuthorGenreSpread, spreadKey, "A", null, "No genres", "{\"a\":1}", "Reason.", 50),
            new NewTidyProposal(TidyProposalKind.AuthorGenreSpread, rejectedKey, "B", null, "No genres", "{\"a\":2}", "Reason.", 50),
            new NewTidyProposal(TidyProposalKind.BookGenres, BookGenresSubject.Key(s.BookIds[2]), "C", null, "Mystery", "{}", "Reason.", 50),
        ]));
        await using (var db = _factory.CreateDbContext())
        {
            var id = await db.TidyProposals.AsNoTracking().Where(p => p.SubjectKey == rejectedKey).Select(p => p.Id).SingleAsync();
            await new RejectTidyProposalHandler(_factory).HandleAsync(new RejectTidyProposal(id));
        }

        var keys = await new GetTidyProposalSubjectKeysHandler(_factory)
            .HandleAsync(new GetTidyProposalSubjectKeys(TidyProposalKind.AuthorGenreSpread));

        Assert.Equal(new[] { spreadKey, rejectedKey }.Order(StringComparer.Ordinal), keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TheWaitingQuery_returnsTheBooksOfWaitingProposalsOfThatKindOnly()
    {
        var s = await SeedAsync();
        var runId = await SeedRunAsync();
        await new RecordTidyProposalsHandler(_factory).HandleAsync(new RecordTidyProposals(runId,
        [
            new NewTidyProposal(TidyProposalKind.AuthorGenreSpread, AuthorGenreSpreadSubject.Key(s.BookIds[0], s.WorkIds[0], s.Procedural), "A", null, "No genres", "{}", "Reason.", 50),
            new NewTidyProposal(TidyProposalKind.BookGenres, BookGenresSubject.Key(s.BookIds[2]), "C", null, "Mystery", "{}", "Reason.", 50),
        ]));
        var handler = new GetBookIdsWithWaitingProposalHandler(_factory);

        Assert.Equal([s.BookIds[0]], await handler.HandleAsync(new GetBookIdsWithWaitingProposal(TidyProposalKind.AuthorGenreSpread)));
        Assert.Equal([s.BookIds[2]], await handler.HandleAsync(new GetBookIdsWithWaitingProposal(TidyProposalKind.BookGenres)));
    }
}
