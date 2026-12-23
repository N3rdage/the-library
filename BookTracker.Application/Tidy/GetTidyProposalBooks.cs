using BookTracker.Application.Tidy.Covers;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Tidy;

/// <summary>
/// Read-model for the /tidy review list's book summaries: for the proposals
/// of one kind and state (filtered exactly as <see cref="GetTidyProposals"/>
/// does), each book that a proposal is about, as it stands now: title, cover,
/// its authors and its works in the book's order. A book summary comes for
/// the kinds whose subject is one book or sits in one: book genres, missing
/// works, book synopsis and an author-wide sub-genre (the book itself), cover (the edition's book) and
/// the three work synopsis kinds (the lowest-id live book holding the work).
/// Each kind's subject key is read with that kind's own key helper. The genre
/// kinds get none: a genre spans many books, so no one book is the
/// context for a merge or a rename. A subject whose book is gone or deleted
/// has no summary. Books come in the order their first proposal appears in
/// the <see cref="GetTidyProposals"/> ordering (kind, subject label, id), and
/// each lists its proposal ids in that order.
/// </summary>
public sealed record GetTidyProposalBooks(TidyProposalKind? Kind, TidyProposalState? State)
    : IQuery<IReadOnlyList<TidyProposalBook>>;

public sealed record TidyProposalBookWork(string Title, IReadOnlyList<string> Authors);

public sealed record TidyProposalBook(
    int BookId,
    string Title,
    string? CoverUrl,
    IReadOnlyList<string> Authors,
    IReadOnlyList<TidyProposalBookWork> Works,
    IReadOnlyList<int> ProposalIds);

public sealed class GetTidyProposalBooksHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : IQueryHandler<GetTidyProposalBooks, IReadOnlyList<TidyProposalBook>>
{
    public async Task<IReadOnlyList<TidyProposalBook>> HandleAsync(GetTidyProposalBooks query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var proposals = db.TidyProposals.AsNoTracking();
        if (query.Kind is { } kind) proposals = proposals.Where(p => p.Kind == kind);
        if (query.State is { } state) proposals = proposals.Where(p => p.State == state);

        var subjects = await proposals
            .OrderBy(p => p.Kind).ThenBy(p => p.SubjectLabel).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Kind, p.SubjectKey })
            .ToListAsync(ct);

        var parsed = new List<(int Id, string Type, int Subject)>();
        foreach (var s in subjects)
        {
            if (Subject(s.Kind, s.SubjectKey) is { } key) parsed.Add((s.Id, key.Type, key.Id));
        }

        var editionIds = parsed.Where(p => p.Type == "edition").Select(p => p.Subject).Distinct().ToList();
        Dictionary<int, int> editionBooks = [];
        if (editionIds.Count > 0)
        {
            editionBooks = await db.Editions.AsNoTracking()
                .Where(e => editionIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.BookId, ct);
        }

        var workIds = parsed.Where(p => p.Type == "work").Select(p => p.Subject).Distinct().ToList();
        Dictionary<int, int> workBooks = [];
        if (workIds.Count > 0)
        {
            // Through Books, so the soft-delete filter keeps deleted books out.
            var links = await db.Books.AsNoTracking()
                .SelectMany(b => b.BookWorks)
                .Where(bw => workIds.Contains(bw.WorkId))
                .Select(bw => new { bw.WorkId, bw.BookId })
                .ToListAsync(ct);
            workBooks = links.GroupBy(x => x.WorkId).ToDictionary(g => g.Key, g => g.Min(x => x.BookId));
        }

        // Proposal ids per book, in proposal order; the dictionary enumerates
        // in insertion order, so the books follow their first appearance.
        var byBook = new Dictionary<int, List<int>>();
        foreach (var (id, type, subject) in parsed)
        {
            int? bookId = null;
            if (type == "book") bookId = subject;
            else if (type == "edition" && editionBooks.TryGetValue(subject, out var eb)) bookId = eb;
            else if (type == "work" && workBooks.TryGetValue(subject, out var wb)) bookId = wb;
            if (bookId is not { } resolved) continue;
            if (!byBook.TryGetValue(resolved, out var ids)) byBook[resolved] = ids = [];
            ids.Add(id);
        }
        if (byBook.Count == 0) return [];

        var bookIds = byBook.Keys.ToList();
        var books = await db.Books.AsNoTracking()
            .Where(b => bookIds.Contains(b.Id))
            .Select(b => new
            {
                b.Id,
                b.Title,
                b.DefaultCoverArtUrl,
                Works = b.BookWorks
                    .OrderBy(bw => bw.Order).ThenBy(bw => bw.WorkId)
                    .Select(bw => new
                    {
                        bw.Work.Title,
                        Authors = bw.Work.WorkAuthors
                            .Where(wa => wa.Role == AuthorRole.Author)
                            .OrderBy(wa => wa.Order)
                            .Select(wa => wa.Author.Name)
                            .ToList(),
                    })
                    .ToList(),
            })
            .ToListAsync(ct);
        var loaded = books.ToDictionary(b => b.Id);

        var result = new List<TidyProposalBook>();
        foreach (var (bookId, ids) in byBook)
        {
            if (!loaded.TryGetValue(bookId, out var b)) continue;
            var works = b.Works.Select(w => new TidyProposalBookWork(w.Title, w.Authors)).ToList();
            result.Add(new TidyProposalBook(
                b.Id, b.Title, b.DefaultCoverArtUrl,
                works.SelectMany(w => w.Authors).Distinct().ToList(),
                works, ids));
        }
        return result;
    }

    // Each kind's subject read back by that kind's own key helper, as its
    // applier reads it: a missing-works key carries the work's title hash
    // after the book id ("book:12:work:<hash>"), so no one shared parse fits.
    private static (string Type, int Id)? Subject(TidyProposalKind kind, string key)
    {
        int id;
        return kind switch
        {
            TidyProposalKind.BookGenres when BookGenresSubject.TryParseBookId(key, out id) => ("book", id),
            TidyProposalKind.MissingWorks when MissingWorksSubject.TryParseBookId(key, out id) => ("book", id),
            TidyProposalKind.AuthorGenreSpread when AuthorGenreSpreadSubject.TryParseBookId(key, out id) => ("book", id),
            TidyProposalKind.BookSynopsisSuggest when BookSynopsisSubject.TryParseBookId(key, out id) => ("book", id),
            TidyProposalKind.Cover when CoverSubject.TryParseEditionId(key, out id) => ("edition", id),
            TidyProposalKind.WorkSynopsisLookup or TidyProposalKind.WorkSynopsisTidy or TidyProposalKind.WorkSynopsisSuggest
                when SynopsisLookupSubject.TryParseWorkId(key, out id) => ("work", id),
            _ => null,
        };
    }
}
