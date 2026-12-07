namespace BookTracker.Mobile.Cache.Presentation;

// ISBN input handling for Bookshelf's Find tab (typed search + scanner).
// Lives here rather than in the page so the unit tests can cover it
// without the MAUI runtime.
public static class IsbnInput
{
    // Exactly 10 or 13 chars: ISBN-10 is 9 digits + a digit-or-X check digit,
    // ISBN-13 is all digits. Lengths 11 and 12 are never an ISBN.
    public static bool LooksLikeIsbn(string q)
    {
        if (q.Length is not (10 or 13)) return false;
        for (int i = 0; i < q.Length; i++)
        {
            var c = q[i];
            if (char.IsAsciiDigit(c)) continue;
            if (c is 'X' or 'x' && i == 9 && q.Length == 10) continue;
            return false;
        }
        return true;
    }

    public static bool IsValidIsbn10(string q)
    {
        if (q.Length != 10) return false;
        var sum = 0;
        for (int i = 0; i < 10; i++)
        {
            var c = q[i];
            int v;
            if (char.IsAsciiDigit(c)) v = c - '0';
            else if (i == 9 && c is 'X' or 'x') v = 10;
            else return false;
            sum += v * (10 - i);
        }
        return sum % 11 == 0;
    }

    public static bool IsValidIsbn13(string q)
    {
        if (q.Length != 13) return false;
        var sum = 0;
        for (int i = 0; i < 13; i++)
        {
            if (!char.IsAsciiDigit(q[i])) return false;
            sum += (q[i] - '0') * (i % 2 == 0 ? 1 : 3);
        }
        return sum % 10 == 0;
    }

    // Whether typing alone should open the result, without Enter. A valid
    // ISBN-13 always qualifies. A valid ISBN-10 qualifies unless it starts with
    // 978/979: those ten characters are most likely the first ten digits of an
    // ISBN-13 still being typed, so auto-opening would fire mid-entry. Such an
    // ISBN-10 is still opened by Enter.
    public static bool ShouldAutoOpen(string q)
    {
        if (q.Length == 13) return IsValidIsbn13(q);
        if (q.Length != 10) return false;
        if (q.StartsWith("978", StringComparison.Ordinal) || q.StartsWith("979", StringComparison.Ordinal)) return false;
        return IsValidIsbn10(q);
    }

    // Strip to digits + a trailing ISBN-10 check 'X'. Shared by the typed path
    // and the scanner so a noisy barcode payload normalises the same way a typed
    // ISBN does before the cache lookup.
    public static string CleanIsbn(string raw) =>
        new string(raw.Where(c => char.IsDigit(c) || c is 'X' or 'x').ToArray());
}
