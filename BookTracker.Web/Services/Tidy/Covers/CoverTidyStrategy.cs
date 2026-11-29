using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;

namespace BookTracker.Web.Services.Tidy.Covers;

/// <summary>
/// The <see cref="TidyProposalKind.Cover"/> strategy: one suggestion per
/// edition with no cover or with a cover URL another book's edition also has
/// (a provider's placeholder), each accepted or rejected on its own. Makes no
/// AI call.
///
/// Order: the books <see cref="GetCoverTidyCandidates"/> returns, by id.
///
/// Examine: for each flagged edition, in order, the first of these that finds
/// a cover different from the current one. The catalogue's cover for the
/// edition's ISBN (confidence 90). Else another edition of the same Open
/// Library work with a cover, preferring the edition's own ISBN (confidence
/// 60); the work comes from the ISBN lookup, or, when that found nothing, from
/// the first title search result whose normalised title is the book's. Else a
/// "needs a photo" suggestion with no URL, which changes nothing when accepted
/// (confidence 100 for no cover, 80 for a shared one). The payload is
/// <see cref="CoverPayload"/> and the subject <see cref="CoverSubject"/>.
/// </summary>
public sealed class CoverTidyStrategy(IDispatcher dispatcher, IBookLookupService lookup) : ITidyStrategy
{
    private const string NeedsPhoto =
        "Needs a photo: no catalogue has a cover for this edition. Accepting changes nothing; add a photo on the Book page.";

    public TidyProposalKind Kind => TidyProposalKind.Cover;

    public Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) =>
        dispatcher.Query(new GetCoverTidyCandidates(), ct);

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookCoverEditions(bookId), ct);
        if (book is null) return [];

        var proposals = new List<NewTidyProposal>();
        foreach (var edition in book.Editions)
            proposals.Add(await ExamineEditionAsync(book, edition, ct));
        return proposals;
    }

    private async Task<NewTidyProposal> ExamineEditionAsync(BookCoverEditions book, CoverEdition edition, CancellationToken ct)
    {
        var flagReason = edition.Flag == CoverTidyFlag.NoCover
            ? "No cover."
            : $"The same cover URL is on {edition.OtherBooks} other book(s), likely a provider placeholder.";

        BookLookupResult? isbnResult = null;
        if (!string.IsNullOrWhiteSpace(edition.Isbn))
        {
            var isbn = edition.Isbn.Trim();
            isbnResult = await lookup.LookupByIsbnAsync(isbn, ct);
            if (IsReplacement(isbnResult?.CoverUrl, edition.CoverUrl))
                return Replacement(book, edition, isbnResult!.CoverUrl!, 90,
                    $"{flagReason} The {isbnResult.Source} catalogue's cover for ISBN {isbn}.");
        }

        var workKey = isbnResult is null ? await FindWorkKeyAsync(book, ct) : isbnResult.WorkKey;
        if (!string.IsNullOrWhiteSpace(workKey))
        {
            var other = PickEdition(await lookup.GetWorkEditionsAsync(workKey, ct), edition);
            if (other is not null)
                return Replacement(book, edition, other.CoverUrl!, 60,
                    $"{flagReason} {OtherEdition(other)}");
        }

        return Build(book, edition, null, NeedsPhoto, edition.Flag == CoverTidyFlag.NoCover ? 100 : 80, flagReason);
    }

    private async Task<string?> FindWorkKeyAsync(BookCoverEditions book, CancellationToken ct)
    {
        var wanted = MissingWorksSubject.NormalizeTitle(book.Title);
        var candidates = await lookup.SearchByTitleAuthorAsync(book.Title, book.Author, ct);
        return candidates.FirstOrDefault(c => MissingWorksSubject.NormalizeTitle(c.Title) == wanted)?.WorkKey;
    }

    private static OnlineEdition? PickEdition(IReadOnlyList<OnlineEdition> editions, CoverEdition edition)
    {
        var usable = editions.Where(e => IsReplacement(e.CoverUrl, edition.CoverUrl)).ToList();
        return usable.FirstOrDefault(e => !string.IsNullOrWhiteSpace(edition.Isbn) && e.Isbn == edition.Isbn!.Trim())
            ?? usable.FirstOrDefault();
    }

    private static bool IsReplacement(string? url, string? current) =>
        !string.IsNullOrWhiteSpace(url) && url.Trim() != current?.Trim();

    private static string OtherEdition(OnlineEdition other)
    {
        var parts = new[] { other.Publisher, other.PublishDate }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim());
        var detail = string.Join(", ", parts);
        return detail.Length == 0
            ? "Another edition of this work on Open Library."
            : $"Another edition of this work on Open Library ({detail}).";
    }

    private static NewTidyProposal Replacement(BookCoverEditions book, CoverEdition edition, string url, int confidence, string reason) =>
        Build(book, edition, url.Trim(), $"Use {url.Trim()}", confidence, reason);

    private static NewTidyProposal Build(
        BookCoverEditions book, CoverEdition edition, string? url, string proposed, int confidence, string reason) =>
        new(TidyProposalKind.Cover,
            CoverSubject.Key(edition.EditionId),
            Truncate(Label(book, edition), TidyProposal.SubjectLabelMaxLength),
            Truncate(string.IsNullOrWhiteSpace(edition.CoverUrl) ? "No cover" : edition.CoverUrl, TidyProposal.ValueMaxLength),
            Truncate(proposed, TidyProposal.ValueMaxLength),
            CoverPayload.Serialize(new CoverPayload(edition.EditionId, url)),
            Truncate(string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), TidyProposal.ReasonMaxLength),
            confidence);

    private static string Label(BookCoverEditions book, CoverEdition edition) =>
        string.IsNullOrWhiteSpace(edition.Isbn)
            ? $"{book.Title} ({edition.Format})"
            : $"{book.Title} (ISBN {edition.Isbn.Trim()})";

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
