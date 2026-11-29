namespace BookTracker.Application.Tidy.Covers;

/// <summary>Why the cover tidy-up looks at an edition: it has no cover, or its
/// cover URL is one another book's edition also has, which is how a provider's
/// placeholder image shows up.</summary>
public enum CoverTidyFlag
{
    NoCover,
    SharedUrl,
}
