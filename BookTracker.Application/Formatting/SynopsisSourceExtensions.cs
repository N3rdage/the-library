using BookTracker.Data.Models;

namespace BookTracker.Application.Formatting;

public static class SynopsisSourceExtensions
{
    /// <summary>The quiet caption shown beside a synopsis; null for None, which
    /// only an absent synopsis carries.</summary>
    public static string? Caption(this SynopsisSource source) => source switch
    {
        SynopsisSource.OpenLibrary => "From Open Library",
        SynopsisSource.GoogleBooks => "From Google Books",
        SynopsisSource.Trove => "From Trove",
        SynopsisSource.Ai => "Written by AI",
        SynopsisSource.Manual => "Typed by you",
        _ => null,
    };
}
