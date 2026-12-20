using System.ComponentModel.DataAnnotations;

namespace BookTracker.Data.Models;

// A specific printing of a Book; part of the Book aggregate (Book → Edition →
// Copy). The scalar fields are written only through the methods below (private
// setters; EF materialises through them regardless of accessibility), so a
// handler cannot bypass an invariant and the compiler enforces it. An Edition is
// created through Book.AddEdition; the internal constructor serves that and the
// tests' seed builder (InternalsVisibleTo), and BookTracker.Application cannot
// reach it. Id stays public for EF and the tests' in-memory graphs.
public class Edition
{
    /// <summary>The most images one edition can have.</summary>
    public const int MaxImages = 12;

    // EF materialisation.
    private Edition() { }

    /// <summary>Stores exactly the values given: nothing is trimmed or
    /// normalised here (<see cref="Book.AddEdition"/> normalises before calling),
    /// so a test seed gets exactly what it passes, including any
    /// <paramref name="copies"/> it attaches.</summary>
    internal Edition(
        string? isbn,
        BookFormat format,
        int? editionNumber,
        DateOnly? datePrinted,
        DatePrecision datePrintedPrecision,
        string? coverUrl,
        bool isUserSupplied,
        Publisher? publisher,
        IEnumerable<Copy>? copies = null)
    {
        Isbn = isbn;
        Format = format;
        EditionNumber = editionNumber;
        DatePrinted = datePrinted;
        DatePrintedPrecision = datePrintedPrecision;
        CoverUrl = coverUrl;
        IsUserSupplied = isUserSupplied;
        Publisher = publisher;
        if (copies is not null) _copies.AddRange(copies);
    }

    public int Id { get; set; }

    public int BookId { get; private set; }

    /// <summary>The owning Book. EF fixes it up from <see cref="Book.Editions"/>
    /// and <see cref="BookId"/>; the setter is internal so the tests can attach a
    /// detached seed to its Book (InternalsVisibleTo). Application cannot set it.</summary>
    public Book Book { get; internal set; } = null!;

    // Nullable to support pre-1974 books that predate ISBN. The unique index
    // in BookTrackerDbContext is filtered (WHERE Isbn IS NOT NULL) so any
    // number of no-ISBN editions can coexist without colliding.
    [MaxLength(20)]
    public string? Isbn { get; private set; }

    public BookFormat Format { get; private set; } = BookFormat.TradePaperback;

    /// <summary>
    /// Edition revision number — 1 for first edition, 2 for the revised
    /// second, etc. Lets the catalogue distinguish e.g. *Joy of Cooking
    /// 3rd ed. (1975)* from *Joy of Cooking 8th ed. (2019)*, which are
    /// materially different content despite sharing a Work. Nullable
    /// because most editions don't surface this on the cover (mass-
    /// market fiction reprints, pre-numbered classics).
    /// </summary>
    public int? EditionNumber { get; private set; }

    public DateOnly? DatePrinted { get; private set; }

    /// <summary>How precise <see cref="DatePrinted"/> is — drives display formatting.</summary>
    public DatePrecision DatePrintedPrecision { get; private set; } = DatePrecision.Day;

    [MaxLength(Book.CoverUrlMaxLength)]
    public string? CoverUrl { get; private set; }

    /// <summary>
    /// True when <see cref="CoverUrl"/> points at a user-uploaded photo
    /// (typically because no online cover was available for a rare or old
    /// edition). Mirrored covers from upstream providers stay false. Used
    /// to (a) flag the cover with a small "your photo" badge in display
    /// surfaces, and (b) skip user-supplied covers if a future re-mirror
    /// pass re-fetches upstream URLs en masse.
    /// </summary>
    public bool IsUserSupplied { get; private set; }

    public int? PublisherId { get; private set; }
    public Publisher? Publisher { get; private set; }

    /// <summary>Written only through <see cref="AddCopy"/>, <see cref="RemoveCopy"/>
    /// and <see cref="AdoptCopiesFrom"/>.</summary>
    public IReadOnlyCollection<Copy> Copies => _copies;
    private readonly List<Copy> _copies = [];

    /// <summary>Adds a Copy to this Edition with optional notes and label
    /// (trimmed, blank stored as null). Throws when the label is longer than
    /// <see cref="Copy.LabelMaxLength"/> characters. Returns the new Copy.</summary>
    public Copy AddCopy(BookCondition condition, DateTime? dateAcquired, string? notes, string? label)
    {
        var copy = new Copy(condition, dateAcquired, notes.TrimToNull(), Copy.CheckedLabel(label));
        _copies.Add(copy);
        return copy;
    }

    /// <summary>Removes a Copy by id; returns true when the Edition is left
    /// with no Copies (the Book then drops the empty Edition).</summary>
    public bool RemoveCopy(int copyId)
    {
        var copy = _copies.FirstOrDefault(c => c.Id == copyId);
        if (copy is not null) _copies.Remove(copy);
        foreach (var image in _images.Where(i => i.CopyId == copyId))
            image.ClearCopy();
        return _copies.Count == 0;
    }

    /// <summary>The edition's photos, unordered (sort by
    /// <see cref="EditionImage.SortOrder"/>). Written only through <see cref="AddImage"/>, <see cref="RemoveImage"/>,
    /// <see cref="RelabelImage"/>, <see cref="ReorderImages"/> and
    /// <see cref="AdoptImagesFrom"/> (and cleared of a removed copy by
    /// <see cref="RemoveCopy"/>); callers must load it, and
    /// <see cref="Copies"/> when naming a copy, so the checks see the real set.</summary>
    public IReadOnlyCollection<EditionImage> Images => _images;
    private readonly List<EditionImage> _images = [];

    /// <summary>Adds a photo at the end of the order, of kind
    /// <paramref name="kind"/>, at <paramref name="url"/>, with an optional
    /// caption (trimmed, blank stored as null) and an optional copy of this
    /// edition it shows. Throws when the edition already has
    /// <see cref="MaxImages"/> images, the URL is blank or too long, the caption
    /// is too long, the kind is not defined, or the copy is not one of this
    /// edition's. Returns the new image.</summary>
    public EditionImage AddImage(EditionImageKind kind, string url, string? caption, int? copyId, DateTime addedAt)
    {
        if (_images.Count >= MaxImages)
            throw new DomainRuleException($"An edition can have at most {MaxImages} images.");
        if (string.IsNullOrWhiteSpace(url))
            throw new DomainRuleException("The image URL is required.");
        var trimmedUrl = url.Trim();
        if (trimmedUrl.Length > Book.CoverUrlMaxLength)
            throw new DomainRuleException($"The image URL must be at most {Book.CoverUrlMaxLength} characters.");
        var checkedCaption = CheckedImageLabel(kind, caption, copyId);

        var sortOrder = _images.Count == 0 ? 0 : _images.Max(i => i.SortOrder) + 1;
        var image = new EditionImage(kind, checkedCaption, trimmedUrl, copyId, sortOrder, addedAt);
        _images.Add(image);
        return image;
    }

    /// <summary>Removes image <paramref name="imageId"/> and closes the gap in
    /// the order. Throws when it is not one of this edition's images. Returns
    /// the removed image (its URL names the blob to delete).</summary>
    public EditionImage RemoveImage(int imageId)
    {
        var image = FindImage(imageId);
        _images.Remove(image);
        var position = 0;
        foreach (var remaining in _images.OrderBy(i => i.SortOrder))
            remaining.MoveTo(position++);
        return image;
    }

    /// <summary>Sets image <paramref name="imageId"/>'s kind, caption (trimmed,
    /// blank stored as null) and copy. Throws when the image is not this
    /// edition's, or on the same checks as <see cref="AddImage"/>.</summary>
    public EditionImage RelabelImage(int imageId, EditionImageKind kind, string? caption, int? copyId)
    {
        var image = FindImage(imageId);
        image.Relabel(kind, CheckedImageLabel(kind, caption, copyId), copyId);
        return image;
    }

    /// <summary>Puts the images in the order of <paramref name="orderedIds"/>.
    /// Throws unless it names every image of this edition exactly once.</summary>
    public void ReorderImages(IReadOnlyList<int> orderedIds)
    {
        if (orderedIds.Count != _images.Count
            || orderedIds.Distinct().Count() != orderedIds.Count
            || orderedIds.Any(id => _images.All(i => i.Id != id)))
            throw new DomainRuleException("The new order must list each of the edition's images exactly once.");

        for (var position = 0; position < orderedIds.Count; position++)
            _images.First(i => i.Id == orderedIds[position]).MoveTo(position);
    }

    private EditionImage FindImage(int imageId) =>
        _images.FirstOrDefault(i => i.Id == imageId)
        ?? throw new DomainRuleException("That image isn't part of this edition.");

    private string? CheckedImageLabel(EditionImageKind kind, string? caption, int? copyId)
    {
        if (!Enum.IsDefined(kind))
            throw new DomainRuleException("Choose what the image shows.");
        var trimmed = caption.TrimToNull();
        if (trimmed?.Length > EditionImage.CaptionMaxLength)
            throw new DomainRuleException($"The caption must be at most {EditionImage.CaptionMaxLength} characters.");
        if (copyId is not null && _copies.All(c => c.Id != copyId))
            throw new DomainRuleException("That copy isn't part of this edition.");
        return trimmed;
    }

    public void UpdateDetails(
        string? isbn,
        BookFormat format,
        DateOnly? datePrinted,
        DatePrecision datePrintedPrecision,
        string? coverUrl,
        Publisher? publisher)
    {
        Isbn = isbn.TrimToNull();
        Format = format;
        DatePrinted = datePrinted;
        DatePrintedPrecision = datePrintedPrecision;
        Publisher = publisher;
        PublisherId = publisher?.Id;
        CoverUrl = coverUrl.TrimToNull();
    }

    public void SetCover(string url, bool userSupplied)
    {
        CoverUrl = url;
        IsUserSupplied = userSupplied;
    }

    /// <summary>Swaps the cover URL alone — the cover mirror replacing an
    /// upstream URL with the blob URL it stored. Unlike <see cref="SetCover"/>
    /// it leaves <see cref="IsUserSupplied"/> as it is, and it stores the URL
    /// as given.</summary>
    public void ReplaceCoverUrl(string url) => CoverUrl = url;

    /// <summary>Reclassifies the binding format (the startup format backfill).</summary>
    public void ChangeFormat(BookFormat format) => Format = format;

    /// <summary>Points this Edition at publisher <paramref name="publisherId"/>
    /// by key (a publisher merge re-pointing the source's editions at the target).</summary>
    public void ReassignPublisher(int publisherId) => PublisherId = publisherId;

    /// <summary>Moves this Edition, with its Copies, to Book <paramref name="bookId"/>
    /// by key (a book merge moving the loser's editions to the winner).</summary>
    public void MoveToBook(int bookId) => BookId = bookId;

    /// <summary>Fills this Edition's empty fields from <paramref name="other"/>
    /// without overwriting any value this Edition already has: the printed date
    /// and its precision as a pair, the cover URL, the publisher (by key) and the
    /// ISBN. Returns how many of those four were filled (an edition merge, where
    /// this Edition is the winner).</summary>
    public int FillBlanksFrom(Edition other)
    {
        var filled = 0;

        if (DatePrinted is null && other.DatePrinted is not null)
        {
            DatePrinted = other.DatePrinted;
            DatePrintedPrecision = other.DatePrintedPrecision;
            filled++;
        }

        if (string.IsNullOrWhiteSpace(CoverUrl) && !string.IsNullOrWhiteSpace(other.CoverUrl))
        {
            CoverUrl = other.CoverUrl;
            filled++;
        }

        if (PublisherId is null && other.PublisherId is not null)
        {
            PublisherId = other.PublisherId;
            filled++;
        }

        if (string.IsNullOrWhiteSpace(Isbn) && !string.IsNullOrWhiteSpace(other.Isbn))
        {
            Isbn = other.Isbn;
            filled++;
        }

        return filled;
    }

    /// <summary>Re-points every Copy of <paramref name="other"/> at this Edition
    /// by key and empties <paramref name="other"/>'s Copies collection, so the
    /// emptied Edition can be deleted without EF cascading to the moved Copies
    /// (an edition merge, where this Edition is the winner). Returns how many
    /// Copies moved. Requires both Editions' Copies loaded.</summary>
    public int AdoptCopiesFrom(Edition other)
    {
        var moved = 0;
        foreach (var copy in other._copies)
        {
            copy.MoveToEdition(Id);
            moved++;
        }
        other._copies.Clear();
        return moved;
    }

    /// <summary>Moves every image of <paramref name="other"/> to this Edition,
    /// after this Edition's own and in <paramref name="other"/>'s order, with
    /// sort orders continuing this Edition's sequence; each keeps its URL, date
    /// added and copy (an edition merge, where this Edition is the winner and
    /// adopts the copies too). Empties <paramref name="other"/>'s Images, so the
    /// emptied Edition can be deleted without EF cascading to the moved images.
    /// Throws, changing nothing, when the two together have more than
    /// <see cref="MaxImages"/> images. Returns how many images moved. Requires
    /// both Editions' Images loaded.</summary>
    public int AdoptImagesFrom(Edition other)
    {
        var total = _images.Count + other._images.Count;
        if (total > MaxImages)
            throw new DomainRuleException(
                $"These editions have {total} images between them; an edition can have at most {MaxImages}. Remove some before merging.");

        var next = _images.Count == 0 ? 0 : _images.Max(i => i.SortOrder) + 1;
        var moving = other._images.OrderBy(i => i.SortOrder).ToList();
        foreach (var image in moving)
        {
            image.MoveToEdition(Id, next++);
            _images.Add(image);
        }
        other._images.Clear();
        return moving.Count;
    }
}
