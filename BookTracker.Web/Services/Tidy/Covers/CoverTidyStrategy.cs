using System.Security.Cryptography;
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
/// its own. Makes at most one AI call per book, a vision check of a doubtful
/// cover (see AI check below).
///
/// Order: the books <see cref="GetCoverTidyCandidates"/> returns, by id.
///
/// Sweep: before the book list is read, the recorded cover hashes of editions
/// that are gone are deleted (<see cref="SweepCoverImageHashes"/>).
///
/// Flags: an edition is flagged when it has no cover, when its cover URL is
/// one another book's edition also has (a provider's placeholder), or, for an
/// edition with a cover and neither of those, when the image itself is
/// unsuitable: the strategy downloads it once (<see cref="ICoverImageDownloader"/>,
/// the cover mirror's safe download) and records the SHA-256 of the bytes with
/// the edition and its URL (<see cref="RecordCoverImageHash"/>). The same hash
/// recorded for another live book's edition, not user-supplied, on that
/// edition's current URL is <see cref="CoverTidyFlag.SameImage"/>: a provider
/// placeholder the cover mirror has copied to a per-edition blob, so its URL no
/// longer matches. This catches duplicates among covers already downloaded; a
/// pair whose first member was examined after the second is caught by the next
/// run. Otherwise the image is measured: a long edge under
/// <see cref="MinLongEdgePixels"/> px is <see cref="CoverTidyFlag.TooSmall"/>;
/// otherwise a width over height ratio above <see cref="MaxAspectRatio"/> or
/// below <see cref="MinAspectRatio"/> is <see cref="CoverTidyFlag.WrongShape"/>.
/// An edition that is not flagged gets no proposal, and neither does one whose
/// cover cannot be downloaded, or, when it is not the same image, decoded (a
/// warning is logged; the run goes on).
///
/// Examine: for each flagged edition, in order, the first of these that finds
/// a cover different from the current one. The catalogue's cover for the
/// edition's ISBN (confidence 90). Else another edition of the same Open
/// Library work with a cover, preferring the edition's own ISBN (confidence
/// 60); the work comes from the ISBN lookup, or, when that found nothing or
/// gave no work, from the first title search result whose normalised title is
/// the book's. For an image flag each candidate is downloaded too (the
/// catalogue's, then at most <see cref="MaxCandidateDownloads"/> other
/// editions) and passed over when it cannot be downloaded or decoded, is itself too small or the
/// wrong shape, or is the same image as the current cover. Else a "needs a
/// photo" suggestion with no URL, which changes nothing when accepted
/// (confidence 100 for no cover, 80 for a shared URL or the same image, 70 for
/// a too small or wrong-shaped one). The payload is
/// <see cref="CoverPayload"/> and the subject <see cref="CoverSubject"/>.
///
/// AI check: a cover flagged by its image (<see cref="CoverTidyFlag.TooSmall"/>,
/// <see cref="CoverTidyFlag.WrongShape"/>, <see cref="CoverTidyFlag.SameImage"/>)
/// is doubtful, not certainly wrong, so the first such edition of a book, in
/// order, has its already downloaded image converted to a JPEG
/// (<see cref="CoverImageProcessor.Process"/>; no call when it cannot be) and
/// sent to <see cref="IAIAssistantService.CheckCoverImageAsync"/> with the
/// book's title and author. No cover and a shared URL are never checked, nor
/// are later doubtful editions of the same book, even when the first one could
/// not be converted. An answer under <see cref="MinCheckConfidence"/>, a null
/// answer, or a failed or timed-out call leaves the
/// proposal, replacement or needs-a-photo, as it was. "Not a cover of this
/// book" adds <see cref="NotThisBookBoost"/> to its confidence (at most 100);
/// "a real cover" takes <see cref="LikelyRealPenalty"/> off (at least
/// <see cref="MinConfidenceAfterCheck"/>); either way the model's reason is
/// appended to the proposal's.
/// </summary>
public sealed class CoverTidyStrategy(
    IDispatcher dispatcher,
    IBookLookupService lookup,
    ICoverImageDownloader downloader,
    IAIAssistantService ai,
    ILogger<CoverTidyStrategy> logger) : ITidyStrategy
{
    /// <summary>A cover whose long edge is under this many pixels is too small.</summary>
    public const int MinLongEdgePixels = 150;

    /// <summary>A cover wider than tall (width over height above this) is the wrong shape.</summary>
    public const double MaxAspectRatio = 1.0;

    /// <summary>A cover narrower than this width over height is the wrong shape.</summary>
    public const double MinAspectRatio = 0.4;

    /// <summary>For an image flag, at most this many other editions of the work
    /// are downloaded and checked as replacements.</summary>
    public const int MaxCandidateDownloads = 5;

    /// <summary>An AI check answer with a confidence below this is ignored.</summary>
    public const int MinCheckConfidence = 50;

    /// <summary>"Not a cover of this book" raises the proposal's confidence by this much, to at most 100.</summary>
    public const int NotThisBookBoost = 15;

    /// <summary>"A real cover of this book" lowers the proposal's confidence by this much.</summary>
    public const int LikelyRealPenalty = 30;

    /// <summary>The lowest confidence a proposal has after a "real cover" answer.</summary>
    public const int MinConfidenceAfterCheck = 10;

    private const int ImageNeedsPhotoConfidence = 70;

    private const string NeedsPhoto =
        "Needs a photo: no catalogue has a cover for this edition. Accepting changes nothing; add a photo on the Book page.";

    public TidyProposalKind Kind => TidyProposalKind.Cover;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        await dispatcher.Send(new SweepCoverImageHashes(), ct);
        return await dispatcher.Query(new GetCoverTidyCandidates(), ct);
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookCoverEditions(bookId), ct);
        if (book is null) return [];

        var proposals = new List<NewTidyProposal>();
        var asked = false;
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

            var proposal = await ExamineEditionAsync(book, edition, found, ct);
            if (found.Image is not null && !asked)
            {
                asked = true;
                var check = await CheckCoverAsync(book, edition, found.Image, ct);
                if (check is not null) proposal = ApplyCheck(proposal, check);
            }
            proposals.Add(proposal);
        }
        return proposals;
    }

    // The downloaded image behind an image flag, kept for the AI check.
    private sealed record CoverImage(byte[] Bytes, string MediaType);

    // Sha256 and Image are the current cover's hash and bytes for an image
    // flag, which also asks for each replacement candidate to be downloaded and
    // checked; both null for a database flag.
    private sealed record FlagReason(CoverTidyFlag Flag, string Reason, string? Sha256 = null, CoverImage? Image = null);

    // Asks the AI whether the current cover is a cover of this book: one call,
    // and only when the bytes convert to a JPEG. The answer when it is usable
    // and sure enough; null otherwise, a timed-out or failed call included.
    private async Task<CoverCheckResult?> CheckCoverAsync(
        BookCoverEditions book, CoverEdition edition, CoverImage image, CancellationToken ct)
    {
        var jpeg = CoverImageProcessor.Process(image.Bytes, image.MediaType);
        if (jpeg is null)
        {
            logger.LogWarning("Cover tidy-up could not convert the cover of edition {EditionId} of book {BookId} for the AI check; skipped.",
                edition.EditionId, book.BookId);
            return null;
        }

        try
        {
            var result = await ai.CheckCoverImageAsync(Convert.ToBase64String(jpeg.Bytes), book.Title, book.Author ?? "", ct);
            return result is not null && result.Confidence >= MinCheckConfidence ? result : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Cover tidy-up AI check failed for edition {EditionId} of book {BookId}; the proposal stands as it was.",
                edition.EditionId, book.BookId);
            return null;
        }
    }

    private static NewTidyProposal ApplyCheck(NewTidyProposal proposal, CoverCheckResult check)
    {
        var (confidence, note) = check.IsThisBook
            ? (Math.Max(MinConfidenceAfterCheck, proposal.Confidence - LikelyRealPenalty),
                $"AI check: looks like a real cover of this book ({check.Reason}).")
            : (Math.Min(100, proposal.Confidence + NotThisBookBoost),
                $"AI check: not a cover of this book ({check.Reason}).");
        return proposal with { Confidence = confidence, Reason = CleanReason($"{proposal.Reason} {note}") };
    }

    // Downloads an edition's cover, records its hash, then checks it against
    // the other books' hashes and measures it; null (no proposal) when the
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

        var sha256 = Sha256Hex(downloaded.Bytes);
        var image = new CoverImage(downloaded.Bytes, downloaded.MediaType);
        await dispatcher.Send(new RecordCoverImageHash(edition.EditionId, edition.CoverUrl!, sha256), ct);

        var others = await dispatcher.Query(new GetSameCoverImageBookCount(book.BookId, sha256), ct);
        if (others > 0)
            return new FlagReason(CoverTidyFlag.SameImage,
                $"The same image is on {others} other book(s), likely a provider placeholder.", sha256, image);

        var size = CoverImageProcessor.Measure(downloaded.Bytes);
        if (size is null)
        {
            logger.LogWarning("Cover tidy-up could not read the cover image of edition {EditionId} of book {BookId}; no proposal.",
                edition.EditionId, book.BookId);
            return null;
        }

        var (width, height) = (size.Value.Width, size.Value.Height);
        return ShapeFlag(width, height) switch
        {
            CoverTidyFlag.TooSmall => new FlagReason(CoverTidyFlag.TooSmall,
                $"The cover is {width}x{height} px, too small for a book.", sha256, image),
            CoverTidyFlag.WrongShape => new FlagReason(CoverTidyFlag.WrongShape,
                $"The cover is {width}x{height} px, the wrong shape for a book.", sha256, image),
            _ => null,
        };
    }

    // TooSmall, WrongShape, or null for an image fit for a book cover.
    private static CoverTidyFlag? ShapeFlag(int width, int height)
    {
        var ratio = (double)width / height;
        if (Math.Max(width, height) < MinLongEdgePixels) return CoverTidyFlag.TooSmall;
        if (ratio > MaxAspectRatio || ratio < MinAspectRatio) return CoverTidyFlag.WrongShape;
        return null;
    }

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // A candidate for a database flag is taken as it is. For an image flag it
    // must download and decode, be neither too small nor the wrong shape, and
    // not be the current cover's image again.
    private async Task<bool> IsSuitableAsync(string url, FlagReason found, CancellationToken ct)
    {
        if (found.Sha256 is null) return true;

        var downloaded = await downloader.DownloadAsync(url, ct);
        if (downloaded is null) return false;
        var size = CoverImageProcessor.Measure(downloaded.Bytes);
        return size is not null
            && ShapeFlag(size.Value.Width, size.Value.Height) is null
            && Sha256Hex(downloaded.Bytes) != found.Sha256;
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
            if (IsReplacement(isbnResult?.CoverUrl, edition.CoverUrl)
                && await IsSuitableAsync(isbnResult!.CoverUrl!.Trim(), found, ct))
                return Replacement(book, edition, isbnResult!.CoverUrl!, 90,
                    $"{flagReason} The {isbnResult.Source} catalogue's cover for ISBN {isbn}.");
        }

        var workKey = isbnResult?.WorkKey;
        if (string.IsNullOrWhiteSpace(workKey)) workKey = await FindWorkKeyAsync(book, ct);
        if (!string.IsNullOrWhiteSpace(workKey))
        {
            var other = await PickEditionAsync(await lookup.GetWorkEditionsAsync(workKey, ct), edition, found, ct);
            if (other is not null)
                return Replacement(book, edition, other.CoverUrl!, 60,
                    $"{flagReason} {OtherEdition(other)}");
        }

        return Build(book, edition, null, NeedsPhoto, NeedsPhotoConfidence(flag), flagReason);
    }

    private static int NeedsPhotoConfidence(CoverTidyFlag flag) => flag switch
    {
        CoverTidyFlag.NoCover => 100,
        CoverTidyFlag.SharedUrl or CoverTidyFlag.SameImage => 80,
        _ => ImageNeedsPhotoConfidence,
    };

    private async Task<string?> FindWorkKeyAsync(BookCoverEditions book, CancellationToken ct)
    {
        var wanted = MissingWorksSubject.NormalizeTitle(book.Title);
        var candidates = await lookup.SearchByTitleAuthorAsync(book.Title, book.Author, ct);
        return candidates.FirstOrDefault(c => MissingWorksSubject.NormalizeTitle(c.Title) == wanted)?.WorkKey;
    }

    // The first suitable edition with a cover, those with the edition's own
    // ISBN first.
    private async Task<OnlineEdition?> PickEditionAsync(
        IReadOnlyList<OnlineEdition> editions, CoverEdition edition, FlagReason found, CancellationToken ct)
    {
        var ownIsbn = edition.Isbn?.Trim();
        var usable = editions
            .Where(e => IsReplacement(e.CoverUrl, edition.CoverUrl))
            .OrderBy(e => !string.IsNullOrWhiteSpace(ownIsbn) && e.Isbn == ownIsbn ? 0 : 1)
            .Take(found.Sha256 is null ? int.MaxValue : MaxCandidateDownloads);
        foreach (var candidate in usable)
            if (await IsSuitableAsync(candidate.CoverUrl!.Trim(), found, ct)) return candidate;
        return null;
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
            CleanReason(reason),
            confidence);

    private static string CleanReason(string reason) =>
        Truncate(string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), TidyProposal.ReasonMaxLength);

    private static string Label(BookCoverEditions book, CoverEdition edition) =>
        string.IsNullOrWhiteSpace(edition.Isbn)
            ? $"{book.Title} ({edition.Format})"
            : $"{book.Title} (ISBN {edition.Isbn.Trim()})";

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
