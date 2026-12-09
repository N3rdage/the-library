using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Genres;

/// <summary>
/// The <see cref="TidyProposalKind.BookGenres"/> strategy: one suggestion per
/// book for the genres of its works.
///
/// Order: the books <see cref="BookGenreRules"/> flags (no genre, a genre
/// beside its own ancestor, fiction genres on a non-fiction book or the
/// reverse) come first, by id, then every other book by id. The run's book
/// limit therefore takes the flagged books first and then a stretch of the
/// rest, the same stretch each time.
///
/// Examine: the rules run first and need no AI. Then one
/// <c>SuggestGenresAsync</c> call, for flagged and sampled books alike. Only
/// names that are in the taxonomy are kept. A non-empty answer is the proposed
/// set for the book's first work; every work then loses a genre whose own
/// ancestor it also carries. No proposal when that leaves every work as it
/// is. The payload is <see cref="BookGenresPayload"/> and holds only the works
/// that change.
/// </summary>
public sealed class BookGenresTidyStrategy(IDispatcher dispatcher, IAIAssistantService ai) : ITidyStrategy
{
    private const int FlaggedConfidence = 80;
    private const int SampledConfidence = 55;

    private IReadOnlyDictionary<int, TaxonomyGenre>? _taxonomy;

    public TidyProposalKind Kind => TidyProposalKind.BookGenres;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var taxonomy = await GetTaxonomyAsync(ct);
        var overview = await dispatcher.Query(new GetBookGenreOverview(), ct);

        var flagged = new List<int>();
        var rest = new List<int>();
        foreach (var book in overview.OrderBy(b => b.BookId))
            (BookGenreRules.Check(book.NonFiction, book.Works, taxonomy).Count > 0 ? flagged : rest).Add(book.BookId);

        return [.. flagged, .. rest];
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookGenres(bookId), ct);
        if (book is null || book.Works.Count == 0) return [];

        var taxonomy = await GetTaxonomyAsync(ct);
        var issues = BookGenreRules.Check(book.NonFiction, book.Works, taxonomy);

        var currentNames = book.Works
            .SelectMany(w => w.GenreIds).Distinct()
            .Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();

        var suggestion = await ai.SuggestGenresAsync(book.Title, book.Author, book.Subtitle, currentNames, ct);

        var byName = taxonomy.Values.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var suggested = suggestion.SuggestedGenres
            .Where(name => byName.ContainsKey(name))
            .Select(name => byName[name])
            .Distinct().ToList();

        var proposed = book.Works
            .Select((work, index) =>
            {
                var ids = index == 0 && suggested.Count > 0 ? suggested : work.GenreIds.ToList();
                var redundant = BookGenreRules.RedundantAncestors(ids, taxonomy);
                return new WorkGenres(work.WorkId, ids.Except(redundant).Order().ToList());
            })
            .ToList();

        var changed = proposed
            .Where(p => !p.GenreIds.SequenceEqual(book.Works.Single(w => w.WorkId == p.WorkId).GenreIds.Order()))
            .Select(p => new BookGenresWorkPayload(p.WorkId, p.GenreIds))
            .ToList();
        if (changed.Count == 0) return [];

        var proposedNames = proposed
            .SelectMany(w => w.GenreIds).Distinct()
            .Select(id => NameOf(id, taxonomy)).Order(StringComparer.Ordinal).ToList();

        return
        [
            new NewTidyProposal(
                TidyProposalKind.BookGenres,
                BookGenresSubject.Key(bookId),
                book.Title,
                currentNames.Count == 0 ? null : Display(currentNames, TidyProposal.ValueMaxLength),
                proposedNames.Count == 0 ? "No genres" : Display(proposedNames, TidyProposal.ValueMaxLength),
                BookGenresPayload.Serialize(changed),
                Reason(issues, suggestion.Reasoning),
                issues.Count > 0 ? FlaggedConfidence : SampledConfidence),
        ];
    }

    private async Task<IReadOnlyDictionary<int, TaxonomyGenre>> GetTaxonomyAsync(CancellationToken ct) =>
        _taxonomy ??= BookGenreRules.Index(await dispatcher.Query(new GetTidyGenreTaxonomy(), ct));

    private static string NameOf(int id, IReadOnlyDictionary<int, TaxonomyGenre> taxonomy) =>
        taxonomy.TryGetValue(id, out var genre) ? genre.Name : $"Genre {id}";

    private static string Display(IReadOnlyList<string> names, int max)
    {
        var text = string.Join(", ", names);
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    private static string Reason(IReadOnlyList<BookGenreIssue> issues, string? reasoning)
    {
        var found = issues.Select(i => i.Kind).Distinct().Order().Select(kind => kind switch
        {
            BookGenreIssueKind.NoGenre => "no genre",
            BookGenreIssueKind.AncestorAlongsideDescendant => "a genre beside its own parent genre",
            _ => "a genre of the other category",
        }).ToList();

        var text = found.Count == 0 ? "" : $"Found {string.Join(", ", found)}. ";
        text += string.IsNullOrWhiteSpace(reasoning) ? "Suggested by the AI." : reasoning.Trim();
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= TidyProposal.ReasonMaxLength ? text : text[..(TidyProposal.ReasonMaxLength - 1)] + "…";
    }
}
