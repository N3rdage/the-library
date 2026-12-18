namespace BookTracker.Application.Books;

/// <summary>The written forms one ISBN can take: hyphens and spaces removed, a
/// trailing X upper-cased, and an ISBN-10 the same book as its 978-prefixed ISBN-13.
/// Check digits are recomputed, not checked.</summary>
public static class IsbnForms
{
    /// <summary>Removes hyphens and spaces and upper-cases a trailing X.</summary>
    public static string Normalise(string isbn) =>
        new string(isbn.Where(c => c is not ('-' or ' ')).ToArray()).ToUpperInvariant();

    /// <summary>The normalised ISBN and, where it has one, its other-length form.</summary>
    public static IReadOnlyList<string> Variants(string isbn)
    {
        var n = Normalise(isbn);
        var other = n.Length switch
        {
            10 when n[..9].All(char.IsAsciiDigit) => To13(n),
            13 when n.StartsWith("978", StringComparison.Ordinal) && n.All(char.IsAsciiDigit) => To10(n),
            _ => null,
        };
        return other is null ? [n] : [n, other];
    }

    /// <summary>The ISBN-13 form where there is one, otherwise the normalised text:
    /// one key for both forms of the same ISBN.</summary>
    public static string Key(string isbn)
    {
        var variants = Variants(isbn);
        return variants.FirstOrDefault(v => v.Length == 13) ?? variants[0];
    }

    private static string To13(string isbn10)
    {
        var body = "978" + isbn10[..9];
        var sum = 0;
        for (var i = 0; i < 12; i++) sum += (body[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return body + (char)('0' + (10 - sum % 10) % 10);
    }

    private static string To10(string isbn13)
    {
        var body = isbn13[3..12];
        var sum = 0;
        for (var i = 0; i < 9; i++) sum += (body[i] - '0') * (10 - i);
        var check = (11 - sum % 11) % 11;
        return body + (check == 10 ? 'X' : (char)('0' + check));
    }
}
