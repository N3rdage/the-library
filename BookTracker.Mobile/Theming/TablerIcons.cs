namespace BookTracker.Mobile.Theming;

/// <summary>
/// Glyph strings for the Tabler icon webfont (bundled as
/// Resources/Fonts/tabler-icons.ttf, registered as the "Tabler" font family).
/// Use with a <see cref="FontImageSource"/>:
/// <code>new FontImageSource { FontFamily = "Tabler", Glyph = TablerIcons.Search }</code>
///
/// Values are the Tabler v3 webfont's Private-Use-Area codepoints (MIT),
/// written as hex ints rather than \u escapes so the (invisible) glyph chars
/// stay unambiguous in source. To add an icon, look up its <c>\eXXXX</c> value
/// in the upstream <c>tabler-icons.css</c> and add a line — the full font is
/// bundled, so any glyph is available.
/// </summary>
public static class TablerIcons
{
    private static string G(int codepoint) => char.ConvertFromUtf32(codepoint);

    // Icon rule: every icon in the app is a Tabler outline glyph from this class,
    // never an emoji, and the two are never mixed on one surface (star ratings
    // stay as text stars).
    //
    // In use: Search (tab bar, Find's field), Star (tab bar, Result page's
    // wishlist banner and button), Books (tab bar, EmptyState default), Book
    // (cover placeholders on BookRow and the Result page), ChevronRight
    // (AuthorRow, collapsed other-editions row), ChevronDown (expanded
    // other-editions row), Check (owned edition rows), Refresh (SyncChip
    // online), WifiOff (SyncChip offline, and the status sheet's offline
    // badge), Wifi (status sheet online badge), Barcode (Find's scan button), X
    // (Find's scan button while the camera is open). The full font is bundled,
    // so add a line here (with its upstream \eXXXX codepoint) when a surface
    // actually needs one.
    public static readonly string Search = G(0xEB1C);
    public static readonly string Star = G(0xEB2E);
    public static readonly string Books = G(0xEFF2);
    public static readonly string Book = G(0xEA39);
    public static readonly string Refresh = G(0xEB13);
    public static readonly string Wifi = G(0xEB52);
    public static readonly string WifiOff = G(0xECFA);
    public static readonly string Barcode = G(0xEBC6);
    public static readonly string X = G(0xEB55);
    public static readonly string ChevronRight = G(0xEA61);
    public static readonly string ChevronDown = G(0xEA5F);
    public static readonly string Check = G(0xEA5E);
}
