using System.ComponentModel.DataAnnotations;

namespace BookTracker.Data.Models;

// The SHA-256 of an edition's cover image as the cover tidy-up last downloaded
// it, with the cover URL it was taken from, so a provider placeholder is caught
// by its content once the cover mirror has copied it to a per-edition blob.
// One row per edition, overwritten when the edition is downloaded again; the
// hash counts only while the edition still has that URL.
//
// No FK to the Edition: it is bookkeeping like CoverMirrorState, outside every
// aggregate, so a row never bumps Book.UpdatedAt; rows whose edition is gone
// (or whose book is soft-deleted) are swept when a cover tidy-up run starts.
// The setters are private and EF materialises through them.
public class CoverImageHash
{
    /// <summary>Length of <see cref="Sha256"/>: the hash as upper-case hex.</summary>
    public const int Sha256Length = 64;

    // EF materialisation.
    private CoverImageHash() { }

    public CoverImageHash(int editionId, string url, string sha256)
    {
        EditionId = editionId;
        Record(url, sha256);
    }

    public int EditionId { get; private set; }

    [Required, MaxLength(500)]
    public string Url { get; private set; } = string.Empty;

    [Required, MaxLength(Sha256Length)]
    public string Sha256 { get; private set; } = string.Empty;

    /// <summary>Replaces the recorded hash with the one just taken from <paramref name="url"/>.</summary>
    public void Record(string url, string sha256)
    {
        Url = url;
        Sha256 = sha256;
    }
}
