namespace BookTracker.Web.Services;

// The wishlist search's ISBN test, shared by the Blazor view model and the Vue
// page's endpoint.
public static class WishlistSearch
{
    public const string InvalidIsbnMessage = "ISBN must be 10 or 13 digits (optional trailing X for ISBN-10).";

    /// <summary>True when the text, keeping only letters and digits, is 10 to 13
    /// characters of digits (a trailing X for an ISBN-10 check digit included);
    /// <paramref name="cleaned"/> is those characters.</summary>
    public static bool TryCleanIsbn(string text, out string cleaned)
    {
        cleaned = new string(text.Where(char.IsLetterOrDigit).ToArray());
        return cleaned.Length is >= 10 and <= 13
            && cleaned.All(c => char.IsDigit(c) || c is 'X' or 'x');
    }
}
