using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Genres;

/// <summary>
/// The <see cref="TidyProposalKind.GenreRename"/> strategy: one suggestion per
/// genre whose name is badly formatted (stray or doubled whitespace, or all
/// lower or all upper case), to rename it to <see cref="GenreNameRules.TidyName"/>.
/// Makes no AI call. A genre whose tidy name is another genre's name, compared
/// case-insensitively, gets none: that is a merge.
///
/// The ids this strategy works in are genre ids, not book ids (the run's
/// "book limit" counts genres, and the examined-book rows hold genre ids).
/// <see cref="GetBookIdsAsync"/> returns the genres that would change, by id;
/// the subject is <c>genre:{id}</c> and the payload
/// <see cref="GenreRenamePayload"/>. Confidence is 90 for a whitespace fix and
/// 75 when the casing changes.
/// </summary>
public sealed class GenreRenameTidyStrategy(IDispatcher dispatcher) : ITidyStrategy
{
    private const int WhitespaceConfidence = 90;
    private const int CaseConfidence = 75;

    public TidyProposalKind Kind => TidyProposalKind.GenreRename;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var genres = await dispatcher.Query(new GetGenreList(), ct);
        return genres.Where(g => TidyNameFor(g, genres) is not null).Select(g => g.Id).Order().ToList();
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var genres = await dispatcher.Query(new GetGenreList(), ct);
        var genre = genres.FirstOrDefault(g => g.Id == bookId);
        if (genre is null || TidyNameFor(genre, genres) is not { } tidy) return [];

        var collapsed = GenreNameRules.CollapseWhitespace(genre.Name);
        var whitespace = collapsed != genre.Name;
        var casing = tidy != collapsed;
        var reason = (whitespace, casing) switch
        {
            (true, true) => "The name has stray spaces and is all in one case.",
            (true, false) => "The name has stray or doubled spaces.",
            _ => "The name is all in one case.",
        };

        return
        [
            new NewTidyProposal(
                TidyProposalKind.GenreRename,
                GenreSubject.Key(genre.Id),
                genre.Name,
                genre.Name,
                tidy,
                new GenreRenamePayload(genre.Id, genre.Name, tidy).Serialize(),
                reason,
                casing ? CaseConfidence : WhitespaceConfidence),
        ];
    }

    // The name to rename to, or null when the name is fine or the tidy name is
    // taken by another genre.
    private static string? TidyNameFor(GenreListItem genre, IReadOnlyList<GenreListItem> genres)
    {
        var tidy = GenreNameRules.TidyName(genre.Name);
        if (tidy == genre.Name) return null;
        return genres.Any(g => g.Id != genre.Id && string.Equals(g.Name, tidy, StringComparison.OrdinalIgnoreCase)) ? null : tidy;
    }
}
