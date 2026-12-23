using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Genres;

/// <summary>
/// The <see cref="TidyProposalKind.AuthorGenreSpread"/> strategy: for an
/// author with three or more works, one suggestion per work to remove each
/// sub-genre that every one of the author's works carries. Makes no AI call:
/// <see cref="AuthorGenreSpreadRules"/> finds them, once per strategy instance.
///
/// <see cref="GetBookIdsAsync"/> returns the books holding at least one
/// finding, by id; <see cref="ExamineAsync"/> returns that book's findings,
/// each its own card. A book with a waiting <c>BookGenres</c> proposal is left
/// out, so two suggestions never wait for the same book. A finding whose
/// subject is already on record for this kind, waiting, accepted or rejected,
/// is dropped before either: the payload is fixed by the subject, so it would
/// not be recorded again, and a book left with nothing new must not take a
/// place in the run's book limit.
///
/// The subject is <see cref="AuthorGenreSpreadSubject"/> and the payload
/// <see cref="AuthorGenreSpreadPayload"/>. The reason says what was found, and
/// when the removal leaves the work with no genre, says so; the proposed value
/// is then "No genres". Confidence is fixed.
/// </summary>
public sealed class AuthorGenreSpreadTidyStrategy(IDispatcher dispatcher) : ITidyStrategy
{
    private const int Confidence = 50;

    private IReadOnlyList<AuthorGenreSpreadFinding>? _findings;
    private IReadOnlyDictionary<int, TaxonomyGenre>? _taxonomy;

    public TidyProposalKind Kind => TidyProposalKind.AuthorGenreSpread;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var findings = await GetFindingsAsync(ct);
        var waiting = await dispatcher.Query(new GetBookIdsWithWaitingProposal(TidyProposalKind.BookGenres), ct);
        return findings.Select(f => f.BookId).Distinct().Where(id => !waiting.Contains(id)).Order().ToList();
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var findings = (await GetFindingsAsync(ct)).Where(f => f.BookId == bookId).ToList();
        if (findings.Count == 0) return [];

        var waiting = await dispatcher.Query(new GetBookIdsWithWaitingProposal(TidyProposalKind.BookGenres), ct);
        if (waiting.Contains(bookId)) return [];

        var taxonomy = _taxonomy!;
        return findings.Select(f => Propose(f, taxonomy)).ToList();
    }

    private static NewTidyProposal Propose(AuthorGenreSpreadFinding f, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy)
    {
        var current = f.WorkGenreIds.Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();
        var remaining = f.WorkGenreIds.Where(id => id != f.GenreId).Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();

        var reason = $"{f.GenreName} is on all {f.WorkCount} of {f.AuthorName}'s works.";
        if (remaining.Count == 0) reason += " Removing it leaves this work with no genre.";

        var label = f.BookWorkCount > 1 ? $"{f.BookTitle}: {f.WorkTitle}" : f.BookTitle;
        return new NewTidyProposal(
            TidyProposalKind.AuthorGenreSpread,
            AuthorGenreSpreadSubject.Key(f.BookId, f.WorkId, f.GenreId),
            Truncate(label, TidyProposal.SubjectLabelMaxLength),
            Truncate(string.Join(", ", current), TidyProposal.ValueMaxLength),
            remaining.Count == 0 ? "No genres" : Truncate(string.Join(", ", remaining), TidyProposal.ValueMaxLength),
            new AuthorGenreSpreadPayload(f.BookId, f.WorkId, f.GenreId).Serialize(),
            Truncate(reason, TidyProposal.ReasonMaxLength),
            Confidence);
    }

    private async Task<IReadOnlyList<AuthorGenreSpreadFinding>> GetFindingsAsync(CancellationToken ct)
    {
        if (_findings is not null) return _findings;
        _taxonomy = BookGenreRules.Index(await dispatcher.Query(new GetTidyGenreTaxonomy(), ct));
        var rows = await dispatcher.Query(new GetAuthorWorkGenres(), ct);
        var recorded = await dispatcher.Query(new GetTidyProposalSubjectKeys(TidyProposalKind.AuthorGenreSpread), ct);
        return _findings = AuthorGenreSpreadRules.Find(rows, _taxonomy)
            .Where(f => !recorded.Contains(AuthorGenreSpreadSubject.Key(f.BookId, f.WorkId, f.GenreId)))
            .ToList();
    }

    private static string NameOf(int id, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy) =>
        taxonomy.TryGetValue(id, out var genre) ? genre.Name : $"Genre {id}";

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
