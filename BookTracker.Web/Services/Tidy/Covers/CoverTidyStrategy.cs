using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;
using BookTracker.Web.Services.Covers;

namespace BookTracker.Web.Services.Tidy.Covers;

/// <summary>
/// The <see cref="TidyProposalKind.Cover"/> strategy: one suggestion per
/// edition whose cover is missing or unsuitable, each accepted or rejected on
/// its own. Makes no AI call.
///
/// Order: the books <see cref="GetCoverTidyCandidates"/> returns, by id.
///
/// Flags: an edition is flagged when it has no cover, when its cover URL is
/// one another book's edition also has (a provider's placeholder), or, for an
/// edition with a cover and neither of those, when the image itself is
/// unsuitable: the strategy downloads it (<see cref="ICoverImageDownloader"/>,
/// the cover mirror's safe download) and measures it. A long edge under
/// <see cref="MinLongEdgePixels"/> px is <see cref="CoverTidyFlag.TooSmall"/>;
/// otherwise a width over height ratio above <see cref="MaxAspectRatio"/> or
/// below <see cref="MinAspectRatio"/> is <see cref="CoverTidyFlag.WrongShape"/>.
/// An edition that is not flagged gets no proposal, and neither does one whose
/// cover cannot be downloaded or decoded (a warning is logged; the run goes
/// on).
///
/// Examine: for each flagged edition, in order, the first of these that finds
/// a cover different from the current one. The catalogue's cover for the
/// edition's ISBN (confidence 90). Else another edition of the same Open
/// Library work with a cover, preferring the edition's own ISBN (confidence
/// 60); the work comes from the ISBN lookup, or, when that found nothing or
/// gave no work, from the first title search result whose normalised title is
/// the book's. Else a "needs a photo" suggestion with no URL, which changes
/// nothing when accepted (confidence 100 for no cover, 80 for a shared one, 70
/// for a too small or wrong-shaped one). The payload is
/// <see cref="CoverPayload"/> and the subject <see cref="CoverSubject"/>.
/// </summary>
public sealed class CoverTidyStrategy(
    IDispatcher dispatcher,
    IBookLookupService lookup,
    ICoverImageDownloader downloader,
    ILogger<CoverTidyStrategy> logger) : ITidyStrategy
{
    /// <summary>A cover whose long edge is under this many pixels is too small.</summary>
    public const int MinLongEdgePixels = 150;

    /// <summary>A cover wider than tall (width over height above this) is the wrong shape.</summary>
    public const double MaxAspectRatio = 1.0;

    /// <summary>A cover narrower than this width over height is the wrong shape.</summary>
    public const double MinAspectRatio = 0.4;

    private const int ImageNeedsPhotoConfidence = 70;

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
        {
            var found = edition.Flag switch
            {
                CoverTidyFlag.NoCover => new FlagReason(CoverTidyFlag.NoCover, "No cover."),
                CoverTidyFlag.SharedUrl => new FlagReason(CoverTidyFlag.SharedUrl,
                    $"The same cover URL is on {edition.OtherBooks} other book(s), likely a provider placeholder."),
                _ => await CheckImageAsync(book, edition, ct),
            };
            if (found is null) continue;
            proposals.Add(await ExamineEditionAsync(book, edition, found, ct));
        }
        return proposals;
    }

    private sealed record FlagReason(CoverTidyFlag Flag, string Reason);

    // Downloads and measures an edition's cover; null (no proposal) when the
    // cover is fine or cannot be checked.
    private async Task<FlagReason?> CheckImageAsync(BookCoverEditions book, CoverEdition edition, CancellationToken ct)
    {
        var downloaded = await downloader.DownloadAsync(edition.CoverUrl!, ct);
        if (downloaded is null)
        {
            logger.LogWarning("Cover tidy-up could not download the cover of edition {EditionId} of book {BookId}; no proposal.",
                edition.EditionId, book.BookId);
            return null;
        }

        var size = CoverImageProcessor.Measure(downloaded.Bytes);
        if (size is null)
        {
            logger.LogWarning("Cover tidy-up could not read the cover image of edition {EditionId} of book {BookId}; no proposal.",
                edition.EditionId, book.BookId);
            return null;
        }

        var (width, height) = (size.Value.Width, size.Value.Height);
        var ratio = (double)width / height;
        if (Math.Max(width, height) < MinLongEdgePixels)
            return new FlagReason(CoverTidyFlag.TooSmall, $"The cover is {width}x{height} px, too small for a book.");
        if (ratio > MaxAspectRatio || ratio < MinAspectRatio)
            return new FlagReason(CoverTidyFlag.WrongShape, $"The cover is {width}x{height} px, the wrong shape for a book.");
        return null;
    }

    private async Task<NewTidyProposal> ExamineEditionAsync(
        BookCoverEditions book, CoverEdition edition, FlagReason found, CancellationToken ct)
    {
        var (flag, flagReason) = (found.Flag, found.Reason);

        BookLookupResult? isbnResult = null;
        if (!string.IsNullOrWhiteSpace(edition.Isbn))
        {
            var isbn = edition.Isbn.Trim();
            isbnResult = await lookup.LookupByIsbnAsync(isbn, ct);
            if (IsReplacement(isbnResult?.CoverUrl, edition.CoverUrl))
                return Replacement(book, edition, isbnResult!.CoverUrl!, 90,
                    $"{flagReason} The {isbnResult.Source} catalogue's cover for ISBN {isbn}.");
        }

        var workKey = isbnResult?.WorkKey;
        if (string.IsNullOrWhiteSpace(workKey)) workKey = await FindWorkKeyAsync(book, ct);
        if (!string.IsNullOrWhiteSpace(workKey))
        {
            var other = PickEdition(await lookup.GetWorkEditionsAsync(workKey, ct), edition);
            if (other is not null)
                return Replacement(book, edition, other.CoverUrl!, 60,
                    $"{flagReason} {OtherEdition(other)}");
        }

        return Build(book, edition, null, NeedsPhoto, NeedsPhotoConfidence(flag), flagReason);
    }

    private static int NeedsPhotoConfidence(CoverTidyFlag flag) => flag switch
    {
        CoverTidyFlag.NoCover => 100,
        CoverTidyFlag.SharedUrl => 80,
        _ => ImageNeedsPhotoConfidence,
    };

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
