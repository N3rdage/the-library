using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Genres;

/// <summary>
/// The <see cref="TidyProposalKind.GenreMerge"/> strategy: one suggestion per
/// genre that is a near-duplicate of another, to merge into it. Makes no AI
/// call: <see cref="GenreNameRules"/> pairs the names and each pair is
/// reviewed on /tidy.
///
/// The ids this strategy works in are genre ids, not book ids (the run's
/// "book limit" counts genres, and the examined-book rows hold genre ids).
/// <see cref="GetBookIdsAsync"/> returns the source genre of every merge
/// <see cref="GenreNameRules.FindMerges"/> finds, by id; the subject is
/// <c>genre:{sourceId}</c> and the payload <see cref="GenreMergePayload"/>.
/// <see cref="ExamineAsync"/> rebuilds the list and returns the merge for that
/// source, none when it is no longer a source. Confidence is 70 for equal
/// normalised names and 50 for names one character apart.
/// </summary>
public sealed class GenreMergeTidyStrategy(IDispatcher dispatcher) : ITidyStrategy
{
    private const int SameNameConfidence = 70;
    private const int OneCharacterConfidence = 50;

    public TidyProposalKind Kind => TidyProposalKind.GenreMerge;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) =>
        (await FindMergesAsync(ct)).Select(c => c.Source.Id).ToList();

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var candidate = (await FindMergesAsync(ct)).FirstOrDefault(c => c.Source.Id == bookId);
        if (candidate is null) return [];

        var (source, target) = (candidate.Source, candidate.Target);
        var rule = candidate.Match == GenreNameMatch.SameName
            ? "The names are the same apart from case, spacing, punctuation or a plural."
            : "The names are one character apart.";

        return
        [
            new NewTidyProposal(
                TidyProposalKind.GenreMerge,
                GenreSubject.Key(source.Id),
                source.Name,
                source.Name,
                $"Merge into {target.Name}",
                new GenreMergePayload(source.Id, source.Name, target.Id, target.Name).Serialize(),
                $"{rule} \"{source.Name}\" has {Works(source.WorkCount)}, \"{target.Name}\" has {Works(target.WorkCount)}.",
                candidate.Match == GenreNameMatch.SameName ? SameNameConfidence : OneCharacterConfidence),
        ];
    }

    private async Task<IReadOnlyList<GenreMergeCandidate>> FindMergesAsync(CancellationToken ct) =>
        GenreNameRules.FindMerges(await dispatcher.Query(new GetGenreList(), ct));

    private static string Works(int count) => $"{count} work{(count == 1 ? "" : "s")}";
}
