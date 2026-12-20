namespace BookTracker.Web.Services.Covers;

/// <summary>A cropped cover photo held in memory until the edition it belongs to
/// exists.</summary>
public sealed record CoverPhoto(byte[] Bytes, string ContentType);

public sealed record CoverUploadResult(bool Success, string? ErrorMessage, string? NewUrl)
{
    public static CoverUploadResult Ok(string url) => new(true, null, url);
    public static CoverUploadResult Failure(string error) => new(false, error, null);
    public static CoverUploadResult Refused(string error) => new(false, error, null) { ImageRefused = true };

    /// <summary>True when the failure is the image itself (wrong type, unreadable,
    /// or too many pixels) rather than storage.</summary>
    public bool ImageRefused { get; init; }
}

/// <summary>
/// Validates a user-supplied cover photo and pushes it to cover storage. It owns
/// the size cap, the media-type check and the user-facing messages; persisting the
/// resulting URL is the caller's job (a <c>SetEditionCover</c> command), so this
/// never touches the database.
/// </summary>
public class CoverPhotoUploader(IBookCoverStorage coverStorage, ILogger<CoverPhotoUploader> logger)
{
    /// <summary>Server-side cap on user-uploaded cover photos. 10 MB is generous
    /// enough to accept a 12MP phone-camera JPEG without rejection while
    /// bounding the worst-case payload through Blazor Server's SignalR pipe
    /// and the resize step in CoverImageProcessor.</summary>
    public const long MaxUploadBytes = 10 * 1024 * 1024;

    public bool IsEnabled => coverStorage.IsEnabled;

    public Task<CoverUploadResult> UploadAsync(byte[] bytes, string contentType, int editionId, CancellationToken ct) =>
        StoreAsync(bytes, contentType, editionId, $"editions/{editionId}", ct);

    /// <summary>Uploads one of an edition's photos to a blob of its own
    /// (<c>images/{editionId}/{guid}</c>) under the same rules as a cover.</summary>
    public Task<CoverUploadResult> UploadImageAsync(byte[] bytes, string contentType, int editionId, CancellationToken ct) =>
        StoreAsync(bytes, contentType, editionId, $"images/{editionId}/{Guid.NewGuid():N}", ct);

    private async Task<CoverUploadResult> StoreAsync(
        byte[] bytes, string contentType, int editionId, string blobKey, CancellationToken ct)
    {
        if (bytes.LongLength > MaxUploadBytes)
        {
            return CoverUploadResult.Failure($"File too large ({bytes.LongLength / 1024 / 1024} MB). Max is {MaxUploadBytes / 1024 / 1024} MB.");
        }

        if (!coverStorage.IsEnabled)
        {
            return CoverUploadResult.Failure("Cover storage is not configured.");
        }

        if (CoverImageProcessor.AllowedMediaType(contentType) is null)
        {
            logger.LogWarning("Cover upload refused for Edition {EditionId}: content type {ContentType} is not an allowed raster image type.",
                editionId, contentType);
            return CoverUploadResult.Failure("That file type isn't supported. Use a JPEG, PNG, GIF or WebP image.");
        }

        try
        {
            var url = await coverStorage.UploadAsync(bytes, contentType, blobKey, ct);
            return CoverUploadResult.Ok(url);
        }
        catch (CoverImageRefusedException)
        {
            // BlobBookCoverStorage has already logged the refusal.
            return CoverUploadResult.Refused(
                $"That image couldn't be read, is under {CoverImageProcessor.MinEdgePixels} pixels on a side, or is larger than {CoverImageProcessor.MaxSourcePixels / 1_000_000} megapixels.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Cover upload failed for Edition {EditionId}.", editionId);
            return CoverUploadResult.Failure("Upload failed. Try again or check the file.");
        }
    }
}
