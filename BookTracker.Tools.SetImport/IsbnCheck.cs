namespace BookTracker.Tools.SetImport;

/// <summary>ISBN-10 and ISBN-13 check-digit rules for the set file.</summary>
public static class IsbnCheck
{
    /// <summary>Removes hyphens and spaces and upper-cases a trailing X.</summary>
    public static string Normalise(string isbn) =>
        new string(isbn.Where(c => c is not ('-' or ' ')).ToArray()).ToUpperInvariant();

    /// <summary>True when the text, already normalised, is a valid ISBN-10 or ISBN-13.</summary>
    public static bool IsValid(string normalised) => normalised.Length switch
    {
        10 => IsValid10(normalised),
        13 => IsValid13(normalised),
        _ => false,
    };

    private static bool IsValid10(string s)
    {
        var sum = 0;
        for (var i = 0; i < 10; i++)
        {
            int v;
            if (char.IsAsciiDigit(s[i])) v = s[i] - '0';
            else if (i == 9 && s[i] == 'X') v = 10;
            else return false;
            sum += v * (10 - i);
        }
        return sum % 11 == 0;
    }

    private static bool IsValid13(string s)
    {
        var sum = 0;
        for (var i = 0; i < 13; i++)
        {
            if (!char.IsAsciiDigit(s[i])) return false;
            sum += (s[i] - '0') * (i % 2 == 0 ? 1 : 3);
        }
        return sum % 10 == 0;
    }
}
