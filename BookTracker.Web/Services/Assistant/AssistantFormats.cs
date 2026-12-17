using BookTracker.Application.Formatting;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Assistant;

/// <summary>Book formats as the assistant speaks them (display names such as
/// "Trade Paperback") against the names the Add book form applies
/// (<c>TradePaperback</c>).</summary>
internal static class AssistantFormats
{
    public const string Accepted = "Hardcover, Trade Paperback, Mass Market Paperback, Large Print";

    /// <summary>The display name of a format's enum name; any other text comes back unchanged.</summary>
    public static string? ToDisplay(string? enumName) =>
        Enum.TryParse<BookFormat>(enumName, ignoreCase: false, out var format) && Enum.IsDefined(format)
            ? format.DisplayName()
            : enumName;

    /// <summary>Reads a display name or an enum name, ignoring case, spaces and hyphens.</summary>
    public static bool TryFromDisplay(string text, out string enumName)
    {
        var wanted = Squash(text);
        foreach (var format in Enum.GetValues<BookFormat>())
        {
            if (Squash(format.ToString()) == wanted || Squash(format.DisplayName()) == wanted)
            {
                enumName = format.ToString();
                return true;
            }
        }
        enumName = "";
        return false;
    }

    private static string Squash(string text) =>
        new string(text.Where(c => c is not (' ' or '-' or '_')).ToArray()).ToUpperInvariant();
}
