using BookTracker.Application.Authors;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Works;

/// <summary>What <see cref="AddContentsToBook"/> did: how many new Works it
/// created and how many lines it skipped because the book already had a Work
/// of that title.</summary>
public sealed record ContentsSaveResult(int Added, int Skipped);

/// <summary>Adds one new Work per line of a book's table of contents, appended
/// to the end of the book's work order in line order. A line's author is its own
/// <see cref="ContentsLine.Author"/>, else <c>DefaultAuthor</c>. A line whose
/// title matches a Work already on the book (or an earlier line, case and
/// surrounding space ignored) is skipped. Throws <see cref="DomainRuleException"/>
/// when there are no lines, a title or author name is too long, or a line to add
/// has no author. Returns (0, 0) when the book is gone.</summary>
public sealed record AddContentsToBook(
    int BookId,
    IReadOnlyList<ContentsLine> Lines,
    string? DefaultAuthor) : ICommand<ContentsSaveResult>;

public sealed class AddContentsToBookHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<AddContentsToBook, ContentsSaveResult>
{
    // Mirror the [MaxLength] on Work.Title and Author.Name.
    private const int MaxTitleLength = 300;
    private const int MaxAuthorLength = 200;

    public async Task<ContentsSaveResult> HandleAsync(AddContentsToBook command, CancellationToken ct = default)
    {
        var lines = command.Lines
            .Select(l => (Title: l.Title?.Trim() ?? "", Author: NullIfBlank(l.Author)))
            .Where(l => l.Title.Length > 0)
            .ToList();
        if (lines.Count == 0)
            throw new DomainRuleException("Paste or type at least one line.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var book = await db.Books
            .Include(b => b.BookWorks).ThenInclude(bw => bw.Work)
            .FirstOrDefaultAsync(b => b.Id == command.BookId, ct);
        if (book is null) return new ContentsSaveResult(0, 0);

        var known = book.BookWorks
            .Select(bw => bw.Work.Title.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var defaultAuthor = NullIfBlank(command.DefaultAuthor);

        var toAdd = new List<(string Title, string Author)>();
        var skipped = 0;
        foreach (var (title, author) in lines)
        {
            if (!known.Add(title))
            {
                skipped++;
                continue;
            }
            if (title.Length > MaxTitleLength)
                throw new DomainRuleException(
                    $"The title starting \"{title[..40]}\" is longer than {MaxTitleLength} characters.");
            var name = author ?? defaultAuthor;
            if (name is null)
                throw new DomainRuleException(
                    $"Work \"{title}\" needs an author — add `/ Author` to the line or fill in the default author.");
            if (name.Length > MaxAuthorLength)
                throw new DomainRuleException(
                    $"The author name for \"{title}\" is longer than {MaxAuthorLength} characters.");
            toAdd.Add((title, name));
        }

        if (toAdd.Count == 0) return new ContentsSaveResult(0, skipped);

        // FindOrCreateAllAsync returns one author per distinct name, in first-seen
        // order, so zip back by position: an existing author whose stored name
        // differs in case from the typed one still maps.
        var names = toAdd.Select(t => t.Author).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var authors = await AuthorResolver.FindOrCreateAllAsync(names, db, ct);
        var byName = names.Zip(authors).ToDictionary(p => p.First, p => p.Second, StringComparer.OrdinalIgnoreCase);

        foreach (var (title, name) in toAdd)
        {
            var work = Work.Create(book, title, null, null, DatePrecision.Day, [byName[name]], []);
            db.Works.Add(work);
        }

        await db.SaveChangesAsync(ct);
        return new ContentsSaveResult(toAdd.Count, skipped);
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
