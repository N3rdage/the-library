namespace BookTracker.Application.Authors;

/// <summary>Reads an author name given either as "Terry Pratchett" or in the
/// catalogue form "Pratchett, Terry, 1948-" (Trove).</summary>
public static class AuthorNameForms
{
    /// <summary>The surname: the part before a comma when there is one, else
    /// the last word. Initials alone are too loose to match on, so only words
    /// longer than one character count. Null when there is none.</summary>
    public static string? Surname(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var comma = name.IndexOf(',');
        var surnamePart = comma >= 0 ? name[..comma] : name;
        return Words(surnamePart).LastOrDefault(w => w.Length > 1);
    }

    /// <summary>The name in "First Surname" order. "Surname, First" and
    /// "Surname, First, 1948-" both give "First Surname", the comma parts with
    /// no letters (dates) dropped; a name with no comma is returned as is.</summary>
    public static string DisplayOrder(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        if (!name.Contains(',')) return name;

        var parts = name.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "";
        var given = parts.Skip(1).Where(p => p.Any(char.IsLetter)).ToList();
        return given.Count == 0 ? parts[0] : $"{string.Join(' ', given)} {parts[0]}";
    }

    /// <summary>The runs of letters and digits in the text.</summary>
    internal static IEnumerable<string> Words(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0) start = i;
            else if (!inWord && start >= 0)
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }
}
