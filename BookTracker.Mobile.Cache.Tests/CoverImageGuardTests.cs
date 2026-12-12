using System.Buffers.Binary;
using BookTracker.Mobile.Cache;
using SkiaSharp;

namespace BookTracker.Mobile.Cache.Tests;

[Trait("Category", "Unit")]
public class CoverImageGuardTests
{
    [Theory]
    [InlineData("https://covers.example/foundation.jpg")]
    [InlineData("HTTPS://covers.example/foundation.jpg")]
    public void IsAllowedUrl_acceptsAnAbsoluteHttpsUrl(string url) =>
        Assert.True(CoverImageGuard.IsAllowedUrl(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://covers.example/foundation.jpg")]
    [InlineData("file:///data/user/0/covers/1.jpg")]
    [InlineData("content://media/external/images/1")]
    [InlineData("/covers/foundation.jpg")]
    [InlineData("covers.example/foundation.jpg")]
    public void IsAllowedUrl_refusesAnythingElse(string? url) =>
        Assert.False(CoverImageGuard.IsAllowedUrl(url));

    [Fact]
    public void IsDecodableWithinPixelCap_acceptsAnOrdinaryImage() =>
        Assert.True(CoverImageGuard.IsDecodableWithinPixelCap(CatalogCacheTests.MakePngBytes(120, 180)));

    [Fact]
    public void IsDecodableWithinPixelCap_refusesAnImageDeclaringTooManyPixels()
    {
        // A real 1x1 PNG whose IHDR is rewritten to declare 10000x10000
        // (100M pixels, over the 40M cap). The guard reads the header only.
        var huge = CatalogCacheTests.MakePngBytes(1, 1);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(16), 10000);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(20), 10000);
        BinaryPrimitives.WriteUInt32BigEndian(huge.AsSpan(29), CatalogCacheTests.PngCrc32(huge.AsSpan(12, 17)));

        Assert.False(CoverImageGuard.IsDecodableWithinPixelCap(huge));
    }

    [Fact]
    public void IsDecodableWithinPixelCap_refusesBytesThatAreNotAnImage() =>
        Assert.False(CoverImageGuard.IsDecodableWithinPixelCap("<html>not a cover</html>"u8.ToArray()));

    [Fact]
    public void IsDecodableWithinPixelCap_refusesAnEmptyBody() =>
        Assert.False(CoverImageGuard.IsDecodableWithinPixelCap([]));

    [Theory]
    [InlineData(8000, 5000, true)]
    [InlineData(8000, 5001, false)]
    public void FitsPixelCap_isInclusiveOfTheCap(int width, int height, bool fits) =>
        Assert.Equal(fits, CoverImageGuard.FitsPixelCap(new SKImageInfo(width, height)));
}
