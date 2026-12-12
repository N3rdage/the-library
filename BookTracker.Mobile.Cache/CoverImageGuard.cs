using SkiaSharp;

namespace BookTracker.Mobile.Cache;

/// <summary>
/// The two checks every cover Bookshelf fetches passes before it is shown: the
/// URL is absolute https, and the image's header declares no more than
/// <see cref="MaxSourcePixels"/>. Shared by the catalog cover cache
/// (<see cref="CatalogCache.EnsureCoverCachedAsync"/>) and the rows that show a
/// cover straight from the network (wishlist rows and online edition rows).
/// </summary>
public static class CoverImageGuard
{
    /// <summary>Largest source image (width x height) decoded for a cover.
    /// Twin of <c>CoverImageProcessor.MaxSourcePixels</c> in BookTracker.Web,
    /// which Mobile.Cache cannot reference. A small, highly compressed image
    /// can declare huge dimensions and exhaust memory on a full decode.</summary>
    public const long MaxSourcePixels = 40_000_000;

    /// <summary>True when <paramref name="url"/> is an absolute https URL.</summary>
    public static bool IsAllowedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>True when the declared size fits <see cref="MaxSourcePixels"/>.</summary>
    public static bool FitsPixelCap(SKImageInfo info) =>
        (long)info.Width * info.Height <= MaxSourcePixels;

    /// <summary>True when <paramref name="bytes"/> carry an image header SkiaSharp
    /// can read and the size it declares fits <see cref="MaxSourcePixels"/>.
    /// Reads the header only; no pixels are decoded.</summary>
    public static bool IsDecodableWithinPixelCap(byte[] bytes)
    {
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(bytes));
            return codec is not null && FitsPixelCap(codec.Info);
        }
        catch (ArgumentNullException)
        {
            return false;
        }
    }
}
