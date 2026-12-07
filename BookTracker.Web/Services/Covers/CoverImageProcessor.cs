using SkiaSharp;

namespace BookTracker.Web.Services.Covers;

// Normalises cover images to a single shape (JPEG, max 1200px on the long
// edge) before they hit blob storage. Only the raster types in
// AllowedMediaTypes are accepted; anything else is refused outright. An
// allowed type that SkiaSharp cannot decode is refused too, as is one whose
// header declares more than MaxSourcePixels (refused before any pixel is
// decoded), so every stored cover is a normalised JPEG. An image with either
// edge under MinEdgePixels is refused as well: providers answer a missing
// cover with a tiny stand-in (Open Library's 1x1 GIF) rather than a 404, and
// it is not a cover. Transparent pixels are flattened onto white before the
// JPEG encode, since JPEG has no alpha and would otherwise store them as black.
// Callers log a refusal and skip the upload.
//
// Uses SkiaSharp, the same imaging library as the Bookshelf cover cache
// (BookTracker.Mobile.Cache). Decode/resize/encode mirrors
// CatalogCache.ResizeToJpeg.
public static class CoverImageProcessor
{
    /// <summary>Long-edge max in pixels. 1200 is plenty for retina displays of a cover thumbnail.</summary>
    public const int MaxEdgePixels = 1200;
    /// <summary>Largest declared width x height (40 megapixels) accepted for decoding; larger images are refused.</summary>
    public const long MaxSourcePixels = 40_000_000;
    /// <summary>
    /// Smallest edge in pixels accepted as a cover; an image narrower or shorter
    /// is refused. Matches the Vue <c>BookCover</c>, which shows its placeholder
    /// for an image under 8 px on either edge.
    /// </summary>
    public const int MinEdgePixels = 8;
    public const int JpegQuality = 85;
    public const string NormalisedContentType = "image/jpeg";
    public const string NormalisedExtension = "jpg";

    /// <summary>Raster media types accepted as cover input.</summary>
    public static readonly IReadOnlySet<string> AllowedMediaTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/gif",
            "image/webp",
        };

    public record ProcessedImage(byte[] Bytes, string ContentType, string Extension);

    /// <summary>
    /// Returns the lower-cased media type of <paramref name="contentType"/>
    /// (parameters such as "; charset=..." stripped) when it is in
    /// <see cref="AllowedMediaTypes"/>; otherwise null. The common
    /// non-standard spelling <c>image/jpg</c> is accepted as <c>image/jpeg</c>.
    /// </summary>
    public static string? AllowedMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return null;

        var mediaType = contentType.Split(';', 2)[0].Trim().ToLowerInvariant();
        if (mediaType == "image/jpg") mediaType = "image/jpeg";
        return AllowedMediaTypes.Contains(mediaType) ? mediaType : null;
    }

    public readonly record struct ImageSize(int Width, int Height);

    /// <summary>
    /// Reads the pixel width and height from the image header without decoding
    /// the pixels. Null when the bytes are not an image SkiaSharp recognises.
    /// </summary>
    public static ImageSize? Measure(byte[] inputBytes)
    {
        try
        {
            using var stream = new MemoryStream(inputBytes);
            using var codec = SKCodec.Create(stream);
            return codec is null ? null : new ImageSize(codec.Info.Width, codec.Info.Height);
        }
        catch
        {
            // As in Process: SkiaSharp can throw on bad input as well as return
            // null; both mean the image cannot be measured.
            return null;
        }
    }

    /// <summary>
    /// Decodes the input, resizes to the long-edge cap if larger, re-encodes as
    /// JPEG, and returns the normalised payload.
    /// Returns null when <paramref name="sourceContentType"/> is not an allowed
    /// raster type, when the header declares more than <see cref="MaxSourcePixels"/>
    /// pixels or an edge under <see cref="MinEdgePixels"/> (both checked before
    /// decoding), or when the bytes cannot be decoded or
    /// encoded (corrupt bytes etc.). The caller logs the null result and skips the upload.
    /// </summary>
    public static ProcessedImage? Process(byte[] inputBytes, string? sourceContentType)
    {
        if (AllowedMediaType(sourceContentType) is null) return null;

        try
        {
            var size = Measure(inputBytes);
            if (size is not { } measured
                || measured.Width < MinEdgePixels
                || measured.Height < MinEdgePixels
                || (long)measured.Width * measured.Height > MaxSourcePixels) return null;

            var normalised = TryNormalise(inputBytes);
            return normalised is null
                ? null
                : new ProcessedImage(normalised, NormalisedContentType, NormalisedExtension);
        }
        catch
        {
            // SkiaSharp can throw (e.g. ArgumentNullException on null bytes) as
            // well as return null; both mean the image cannot be normalised.
            return null;
        }
    }

    // Decode -> (resize if over the long-edge cap) -> JPEG encode. Returns null
    // when the bytes aren't a decodable image (SKBitmap.Decode returns null).
    // SkiaSharp's Resize takes SKSamplingOptions (the SKFilterQuality
    // replacement); Mitchell cubic is a good downscale fit for cover art and
    // matches the Mobile cover cache.
    private static byte[]? TryNormalise(byte[] inputBytes)
    {
        using var source = SKBitmap.Decode(inputBytes);
        if (source is null) return null;

        var longEdge = Math.Max(source.Width, source.Height);
        if (longEdge <= MaxEdgePixels)
        {
            // Under the cap — re-encode the decoded bitmap to JPEG so the format
            // is still normalised.
            return EncodeJpeg(source);
        }

        var scale = (double)MaxEdgePixels / longEdge;
        // Floor each edge at 1px so an extreme aspect ratio (e.g. 3000x1, where the
        // short edge rounds to 0) can't produce a zero-dimension SKImageInfo —
        // Resize returns null on that and the cover would be skipped.
        // Mirrors CatalogCache.ScaleToLongEdge.
        var newWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
        var newHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var resized = source.Resize(
            new SKImageInfo(newWidth, newHeight, source.ColorType, source.AlphaType),
            new SKSamplingOptions(SKCubicResampler.Mitchell));
        if (resized is null) return null;

        return EncodeJpeg(resized);
    }

    // Draws the bitmap onto an opaque white canvas first, so transparent or
    // translucent pixels come out white (or blended toward white) rather than
    // black once JPEG drops the alpha channel.
    private static byte[]? EncodeJpeg(SKBitmap bitmap)
    {
        using var flattened = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var source = SKImage.FromBitmap(bitmap))
        using (var canvas = new SKCanvas(flattened))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawImage(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        }

        using var image = SKImage.FromBitmap(flattened);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return encoded?.ToArray();
    }
}
