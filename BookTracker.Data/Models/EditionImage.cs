using System.ComponentModel.DataAnnotations;

namespace BookTracker.Data.Models;

/// <summary>What an <see cref="EditionImage"/> shows.</summary>
public enum EditionImageKind
{
    Front = 0,
    Back = 1,
    Spine = 2,
    TitlePage = 3,
    Inscription = 4,
    Plate = 5,
    Other = 6,
}

// A photo of an Edition (front, back, spine, an inscription), optionally of one
// particular Copy; part of the Book aggregate through its Edition. Created and
// written only through Edition's methods (AddImage / RemoveImage / RelabelImage /
// ReorderImages / AdoptImagesFrom): the constructor is internal and the setters are private, so a
// handler cannot bypass the edition's rules. Id stays public for EF and the
// tests' in-memory graphs.
public class EditionImage
{
    public const int CaptionMaxLength = 200;

    // EF materialisation.
    private EditionImage() { }

    /// <summary>Stores exactly the values given (<see cref="Edition.AddImage"/>
    /// checks them before calling).</summary>
    internal EditionImage(EditionImageKind kind, string? caption, string url, int? copyId, int sortOrder, DateTime addedAt)
    {
        Kind = kind;
        Caption = caption;
        Url = url;
        CopyId = copyId;
        SortOrder = sortOrder;
        AddedAt = addedAt;
    }

    public int Id { get; set; }

    public int EditionId { get; private set; }

    public Edition Edition { get; private set; } = null!;

    /// <summary>The copy this image shows, when it shows one copy rather than
    /// the edition in general; must be a copy of the same edition.</summary>
    public int? CopyId { get; private set; }

    public Copy? Copy { get; private set; }

    public EditionImageKind Kind { get; private set; }

    [MaxLength(CaptionMaxLength)]
    public string? Caption { get; private set; }

    [MaxLength(Book.CoverUrlMaxLength)]
    public string Url { get; private set; } = string.Empty;

    /// <summary>Position among the edition's images, from 0.</summary>
    public int SortOrder { get; private set; }

    public DateTime AddedAt { get; private set; }

    internal void Relabel(EditionImageKind kind, string? caption, int? copyId)
    {
        Kind = kind;
        Caption = caption;
        CopyId = copyId;
    }

    internal void MoveTo(int sortOrder) => SortOrder = sortOrder;

    /// <summary>Re-points this image at Edition <paramref name="editionId"/> by
    /// key, at position <paramref name="sortOrder"/> (an edition merge).</summary>
    internal void MoveToEdition(int editionId, int sortOrder)
    {
        EditionId = editionId;
        SortOrder = sortOrder;
    }

    internal void ClearCopy()
    {
        CopyId = null;
        Copy = null;
    }
}
