using BookTracker.Application;
using BookTracker.Application.Formatting;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Synopsis;

/// <summary>
/// The <see cref="TidyProposalKind.WorkSynopsisLookup"/> strategy: for a book
/// whose one work has no synopsis, looks the book up in the catalogues again
/// and proposes the cleaned description (<c>SynopsisCleaner</c> has already run
/// in <see cref="IBookLookupService"/>) with its provider. Makes no AI call,
/// and a work with a synopsis of any source is never proposed against.
///
/// Order: the books <see cref="GetSynopsisLookupCandidates"/> returns, by id.
///
/// Examine: none when the book is gone, no longer has exactly one work, or its
/// work now has a synopsis. Otherwise its ISBNs, in edition order, are looked
/// up with <c>LookupByIsbnAsync</c>, at most <see cref="MaxIsbnLookups"/> of
/// them; the first result with a non-blank description from a catalogue wins.
/// The proposal's subject is the work (<see cref="SynopsisLookupSubject"/>),
/// its confidence <see cref="Confidence"/>, its payload the full text
/// (<see cref="SynopsisLookupPayload"/>) and its proposed value that text cut
/// to the value limit.
/// </summary>
public sealed class WorkSynopsisLookupTidyStrategy(IDispatcher dispatcher, IBookLookupService lookup) : ITidyStrategy
{
    /// <summary>At most this many of a book's ISBNs are looked up.</summary>
    public const int MaxIsbnLookups = 3;

    public const int Confidence = 90;

    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisLookup;

    public Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) =>
        dispatcher.Query(new GetSynopsisLookupCandidates(), ct);

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookSynopsisLookup(bookId), ct);
        if (book is null || book.Works.Count != 1 || book.Works[0].HasSynopsis) return [];
        var work = book.Works[0];

        foreach (var isbn in book.Isbns.Take(MaxIsbnLookups))
        {
            var result = await lookup.LookupByIsbnAsync(isbn, ct);
            if (result is null || string.IsNullOrWhiteSpace(result.Description)) continue;
            if (result.DescriptionSource is not (SynopsisSource.OpenLibrary or SynopsisSource.GoogleBooks or SynopsisSource.Trove)) continue;

            var text = result.Description.Trim();
            if (text.Length > SynopsisRules.MaxLength) text = text[..SynopsisRules.MaxLength];

            return
            [
                new NewTidyProposal(
                    TidyProposalKind.WorkSynopsisLookup,
                    SynopsisLookupSubject.Key(work.WorkId),
                    Truncate(book.Title, TidyProposal.SubjectLabelMaxLength),
                    "",
                    Truncate(text, TidyProposal.ValueMaxLength),
                    SynopsisLookupPayload.Serialize(new SynopsisLookupPayload(work.WorkId, text, result.DescriptionSource)),
                    Truncate($"{result.DescriptionSource.Caption()}, looked up by ISBN {isbn}.", TidyProposal.ReasonMaxLength),
                    Confidence),
            ];
        }

        return [];
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
