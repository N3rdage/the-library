using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Tidy.Genres;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Genres;

// Unit tests for the GenreMerge and GenreRename strategies with the dispatcher faked.
[Trait("Category", TestCategories.Unit)]
public class GenreTidyStrategyTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private void Stub(params GenreListItem[] genres) =>
        _dispatcher.Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>()).Returns(genres);

    private static GenreListItem G(int id, string name, int works = 0, int? parent = null) =>
        new(id, name, parent, works, 0);

    [Fact]
    public void Kinds()
    {
        Assert.Equal(TidyProposalKind.GenreMerge, new GenreMergeTidyStrategy(_dispatcher).Kind);
        Assert.Equal(TidyProposalKind.GenreRename, new GenreRenameTidyStrategy(_dispatcher).Kind);
    }

    [Fact]
    public async Task Merge_ids_areTheSourceGenres_ascending()
    {
        Stub(G(1, "Short Story", 5), G(2, "Short Stories", 2), G(3, "Thriller"), G(4, "Thrillers"), G(5, "History"));

        var ids = await new GenreMergeTidyStrategy(_dispatcher).GetBookIdsAsync(CancellationToken.None);

        Assert.Equal([2, 4], ids);
    }

    [Fact]
    public async Task Merge_examine_proposesTheSourceIntoTheTarget()
    {
        Stub(G(1, "Short Story", 5), G(2, "Short Stories", 2));

        var proposal = Assert.Single(await new GenreMergeTidyStrategy(_dispatcher).ExamineAsync(2, CancellationToken.None));

        Assert.Equal((TidyProposalKind.GenreMerge, "genre:2", "Short Stories"), (proposal.Kind, proposal.SubjectKey, proposal.SubjectLabel));
        Assert.Equal("Short Stories", proposal.CurrentValue);
        Assert.Equal("Merge into Short Story", proposal.ProposedValue);
        Assert.Equal("""{"sourceId":2,"sourceName":"Short Stories","targetId":1,"targetName":"Short Story"}""", proposal.Payload);
        Assert.Contains("2 works", proposal.Reason);
        Assert.Contains("5 works", proposal.Reason);
        Assert.Equal(70, proposal.Confidence);
    }

    [Fact]
    public async Task Merge_examine_oneCharacterApart_hasLowerConfidence()
    {
        Stub(G(1, "Biography", 5), G(2, "Biographe", 1));

        var proposal = Assert.Single(await new GenreMergeTidyStrategy(_dispatcher).ExamineAsync(2, CancellationToken.None));

        Assert.Equal(50, proposal.Confidence);
        Assert.Contains("1 work,", proposal.Reason);
    }

    [Fact]
    public async Task Merge_examine_aGenreThatIsNotASource_proposesNothing()
    {
        Stub(G(1, "Short Story", 5), G(2, "Short Stories", 2));

        Assert.Empty(await new GenreMergeTidyStrategy(_dispatcher).ExamineAsync(1, CancellationToken.None));
        Assert.Empty(await new GenreMergeTidyStrategy(_dispatcher).ExamineAsync(99, CancellationToken.None));
    }

    [Fact]
    public async Task Rename_ids_areTheGenresThatWouldChange_exceptWhereTheTidyNameIsTaken()
    {
        Stub(G(1, "Space Opera"), G(2, "space  opera"), G(3, "  Horror "), G(4, "HORROR FICTION"), G(5, "Horror"));

        var ids = await new GenreRenameTidyStrategy(_dispatcher).GetBookIdsAsync(CancellationToken.None);

        Assert.Equal([4], ids);
    }

    [Fact]
    public async Task Rename_examine_whitespaceOnly()
    {
        Stub(G(3, "  Horror  Stories "));

        var proposal = Assert.Single(await new GenreRenameTidyStrategy(_dispatcher).ExamineAsync(3, CancellationToken.None));

        Assert.Equal((TidyProposalKind.GenreRename, "genre:3"), (proposal.Kind, proposal.SubjectKey));
        Assert.Equal("  Horror  Stories ", proposal.CurrentValue);
        Assert.Equal("Horror Stories", proposal.ProposedValue);
        Assert.Equal("""{"genreId":3,"currentName":"  Horror  Stories ","proposedName":"Horror Stories"}""", proposal.Payload);
        Assert.Equal(90, proposal.Confidence);
        Assert.Contains("spaces", proposal.Reason);
    }

    [Fact]
    public async Task Rename_examine_casing_hasLowerConfidence()
    {
        Stub(G(4, "historical fiction"));

        var proposal = Assert.Single(await new GenreRenameTidyStrategy(_dispatcher).ExamineAsync(4, CancellationToken.None));

        Assert.Equal("Historical Fiction", proposal.ProposedValue);
        Assert.Equal(75, proposal.Confidence);
        Assert.Contains("one case", proposal.Reason);
    }

    [Fact]
    public async Task Rename_examine_goodNameOrGoneGenre_proposesNothing()
    {
        Stub(G(1, "Space Opera"));

        Assert.Empty(await new GenreRenameTidyStrategy(_dispatcher).ExamineAsync(1, CancellationToken.None));
        Assert.Empty(await new GenreRenameTidyStrategy(_dispatcher).ExamineAsync(9, CancellationToken.None));
    }
}
