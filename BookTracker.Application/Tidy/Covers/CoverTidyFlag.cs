namespace BookTracker.Application.Tidy.Covers;

/// <summary>Why the cover tidy-up wants to replace an edition's cover: it has
/// none, its URL is one another book's edition also has (which is how a
/// provider's placeholder image shows up), or the image itself is too small or
/// the wrong shape for a book cover. The first two come from the database; the
/// image flags are set by the strategy after it downloads and measures the
/// cover.</summary>
public enum CoverTidyFlag
{
    NoCover,
    SharedUrl,
    TooSmall,
    WrongShape,
}
