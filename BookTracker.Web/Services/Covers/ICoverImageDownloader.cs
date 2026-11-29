namespace BookTracker.Web.Services.Covers;

/// <summary>An upstream cover image as downloaded: its bytes and the allowed
/// raster media type (lower-cased, e.g. <c>image/jpeg</c>).</summary>
public sealed record DownloadedCover(byte[] Bytes, string MediaType);

// The safe download the cover mirror uses, for callers that only need the
// image: the same URL policy, redirect handling, content type, size and time
// limits (see BlobBookCoverStorage), and it works whether or not blob storage
// is enabled.
public interface ICoverImageDownloader
{
    /// <summary>
    /// Downloads <paramref name="url"/>. Null when the URL, a redirect, the
    /// content type or the size is refused, the status is not a success, or the
    /// download fails or times out; the reason is logged. Throws only
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> is
    /// cancelled.
    /// </summary>
    Task<DownloadedCover?> DownloadAsync(string url, CancellationToken ct);
}
