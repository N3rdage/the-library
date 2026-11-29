using MudBlazor;
using MudBlazor.Utilities;

namespace BookTracker.Tests.Theme;

/// <summary>WCAG 2.1 relative luminance and contrast ratio.</summary>
internal static class WcagContrast
{
    public static double Ratio(MudColor a, MudColor b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static double Ratio(string hexA, string hexB) => Ratio(new MudColor(hexA), new MudColor(hexB));

    public static double Luminance(MudColor c) =>
        0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
