using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using AuthorResolver = BookTracker.Application.Authors.AuthorResolver;

namespace BookTracker.Application.Books;

/// <summary>Fills in a placeholder volume (one "Add a set" made) with a real
/// book's details: the book's title and cover, its one Work's title (the book's
/// title when none is given), subtitle and contributors, and its no-ISBN edition's
/// ISBN, format, date, publisher and cover (the book's cover when none is given).
/// Copies, series membership, status, rating, tags and notes stay as they were.
/// A cover left empty keeps the placeholder's own. Throws
/// <see cref="NotFoundException"/> for a missing book and
/// <see cref="DomainRuleException"/> when the book is not a placeholder (an
/// edition with an ISBN, not exactly one Work, or a Work another book shares),
/// the ISBN is blank or already in the library, or no contributor is usable.</summary>
public sealed record FillPlaceholderVolume(
    int BookId,
    string Title,
    string? WorkTitle,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<ContributorInput> Contributors,
    string Isbn,
    BookFormat Format,
    DateOnly? DatePrinted,
    DatePrecision DatePrintedPrecision,
    string? PublisherName,
    string? CoverUrl,
    string? EditionCoverUrl) : ICommand;

public sealed class FillPlaceholderVolumeHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<FillPlaceholderVolume>
{
    public async Task HandleAsync(FillPlaceholderVolume command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var book = await db.Books
            .Include(b => b.Editions)
            .Include(b => b.Works).ThenInclude(w => w.Books)
            // AssignAuthorship clears the loaded rows; unloaded, the old credits would stay.
            .Include(b => b.Works).ThenInclude(w => w.WorkAuthors)
            .FirstOrDefaultAsync(b => b.Id == command.BookId, ct)
            ?? throw new NotFoundException($"Book {command.BookId} not found.");

        if (book.Editions.Any(e => e.Isbn is not null))
            throw new DomainRuleException("That book is no longer a placeholder: one of its editions already has an ISBN.");
        if (book.Works.Count != 1 || book.Editions.Count == 0 || book.Works.Single().Books.Count > 1)
            throw new DomainRuleException("That book is no longer a placeholder: it has more than one work, or its work is on another book.");

        var isbn = command.Isbn?.Trim();
        if (string.IsNullOrEmpty(isbn))
            throw new DomainRuleException("An ISBN is required to fill in a placeholder.");
        await IsbnGuard.EnsureUniqueAsync(db, isbn, ct);

        var authors = await AuthorResolver.FindOrCreateAllAsync(command.Authors, db, ct);
        var contributors = new List<(Author Person, AuthorRole Role)>();
        foreach (var entry in command.Contributors)
        {
            if (string.IsNullOrWhiteSpace(entry.Name)) continue;
            contributors.Add((await AuthorResolver.FindOrCreateAsync(entry.Name, db, ct), entry.Role));
        }
        if (authors.Count == 0 && contributors.Count == 0)
            throw new DomainRuleException(
                "At least one contributor (author, editor, or other role) is required to save a Work.");
        var publisher = await PublisherResolver.ResolveAsync(db, command.PublisherName, ct);

        var edition = book.Editions.OrderBy(e => e.Id).First();
        book.UpdateDetails(command.Title, book.Category, command.CoverUrl ?? book.DefaultCoverArtUrl);
        var work = book.Works.Single();
        work.UpdateDetails(command.WorkTitle ?? command.Title, command.Subtitle);
        work.AssignAuthorship(authors, contributors);
        edition.UpdateDetails(
            isbn, command.Format, command.DatePrinted, command.DatePrintedPrecision,
            command.EditionCoverUrl ?? command.CoverUrl ?? edition.CoverUrl, publisher);

        await IsbnGuard.SaveTranslatingDuplicateAsync(db, isbn, ct);
    }
}
