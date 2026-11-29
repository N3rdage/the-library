using BookTracker.Application.Authors;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy.Works;

/// <summary>The id of a work already in the library (on a book that is not
/// deleted) with this title and this first Author-role author, compared
/// normalised and in "First Surname" order, or null. Lowest id when several match.</summary>
public sealed record FindLibraryWork(string Title, string? Author) : IQuery<int?>;

public sealed class FindLibraryWorkHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<FindLibraryWork, int?>
{
    // The SQL narrowing is loose on purpose so the normalised comparison in
    // memory can be exact; the cap keeps a common word from pulling the table.
    private const int CandidatePoolSize = 200;

    public async Task<int?> HandleAsync(FindLibraryWork query, CancellationToken ct = default)
    {
        var wantedTitle = MissingWorksSubject.NormalizeTitle(query.Title);
        var wantedAuthor = Duplicates.DuplicateNormalization.Author(AuthorNameForms.DisplayOrder(query.Author));
        var surname = AuthorNameForms.Surname(query.Author);
        if (wantedTitle.Length == 0 || wantedAuthor.Length == 0 || surname is null) return null;

        var word = wantedTitle.Split(' ').OrderByDescending(w => w.Length).First();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var candidates = await db.Works.AsNoTracking()
            .Where(w => w.Books.Any() && w.Title.Contains(word))
            .Select(w => new
            {
                w.Id,
                w.Title,
                Author = w.WorkAuthors
                    .Where(wa => wa.Role == AuthorRole.Author)
                    .OrderBy(wa => wa.Order)
                    .Select(wa => wa.Author.Name)
                    .FirstOrDefault(),
            })
            .Where(w => w.Author != null && w.Author.Contains(surname))
            .OrderBy(w => w.Id)
            .Take(CandidatePoolSize)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(c =>
            MissingWorksSubject.NormalizeTitle(c.Title) == wantedTitle
            && Duplicates.DuplicateNormalization.Author(AuthorNameForms.DisplayOrder(c.Author)) == wantedAuthor)?.Id;
    }
}
