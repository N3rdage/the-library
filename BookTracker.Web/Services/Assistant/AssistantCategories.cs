using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Assistant;

/// <summary>Book categories as the assistant speaks them ("Fiction", "Non-fiction")
/// against the names the Add book form applies (<c>Fiction</c>, <c>NonFiction</c>).</summary>
internal static class AssistantCategories
{
    public const string Accepted = "Fiction, Non-fiction";

    /// <summary>The display name of a category's enum name; any other text comes back unchanged.</summary>
    public static string? ToDisplay(string? enumName) =>
        Enum.TryParse<BookCategory>(enumName, ignoreCase: false, out var category) && Enum.IsDefined(category)
            ? Display(category)
            : enumName;

    /// <summary>Reads a display name or an enum name, ignoring case, spaces and hyphens.</summary>
    public static bool TryFromDisplay(string text, out string enumName)
    {
        var wanted = Squash(text);
        foreach (var category in Enum.GetValues<BookCategory>())
        {
            if (Squash(category.ToString()) == wanted)
            {
                enumName = category.ToString();
                return true;
            }
        }
        enumName = "";
        return false;
    }

    private static string Display(BookCategory category) => category == BookCategory.NonFiction ? "Non-fiction" : category.ToString();

    private static string Squash(string text) =>
        new string(text.Where(c => c is not (' ' or '-' or '_')).ToArray()).ToUpperInvariant();
}
