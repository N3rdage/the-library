namespace BookTracker.Web.Services.Covers;

/// <summary>
/// Thrown by <see cref="IBookCoverStorage.UploadAsync"/> when
/// <see cref="CoverImageProcessor"/> refuses the bytes: not an allowed raster
/// type, not decodable, or declaring more than
/// <see cref="CoverImageProcessor.MaxSourcePixels"/> pixels. The fault is in the
/// image the caller sent, so the API answers 400 rather than 502.
/// </summary>
public sealed class CoverImageRefusedException(string message) : InvalidOperationException(message);
