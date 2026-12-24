using BookTracker.Application.Duplicates;
using BookTracker.Application.Tidy.Works;

namespace BookTracker.Application.Books;

/// <summary>A work as the contents page comparison sees it: its first author's name, if any.</summary>
public sealed record ComparisonWork(int Id, string Title, string? Author);

/// <summary>One entry the AI read off a contents page.</summary>
public sealed record ContentsEntry(string Title, string? Author, bool Unreadable);

public enum ContentsLineStatus { OnBook, ExistingWork, New }

/// <summary>An entry with its verdict; <see cref="Matched"/> is the work it matches, none when New.</summary>
public sealed record ContentsLineResult(ContentsEntry Entry, ContentsLineStatus Status, ComparisonWork? Matched);

public sealed record ContentsComparison(IReadOnlyList<ContentsLineResult> Lines, IReadOnlyList<ComparisonWork> NotOnPage);

/// <summary>
/// Sorts what a contents page lists against the works already on the book and
/// the rest of the library. An entry is on the book when its title equals one of
/// the book's works (equal under <c>DuplicateNormalization.Title</c>, which ignores case, punctuation, spacing and a leading article) or is near one; it is an existing
/// work when the library holds one with the same or a near title and the same
/// author, which needs an author printed on the page; otherwise it is new. An
/// unreadable entry is always new.
/// </summary>
public static class ContentsPageComparison
{
    public static ContentsComparison Compare(
        IReadOnlyList<ContentsEntry> entries,
        IReadOnlyList<ComparisonWork> bookWorks,
        IReadOnlyList<ComparisonWork> libraryWorks)
    {
        var matchedIds = new HashSet<int>();
        var lines = new List<ContentsLineResult>(entries.Count);

        foreach (var entry in entries)
        {
            if (entry.Unreadable)
            {
                lines.Add(new ContentsLineResult(entry, ContentsLineStatus.New, null));
                continue;
            }

            var onBook = Find(entry, bookWorks, authorMustAgree: false);
            if (onBook is not null)
            {
                matchedIds.Add(onBook.Id);
                lines.Add(new ContentsLineResult(entry, ContentsLineStatus.OnBook, onBook));
                continue;
            }

            var existing = DuplicateNormalization.Author(entry.Author).Length == 0
                ? null
                : Find(entry, libraryWorks, authorMustAgree: true);
            lines.Add(existing is null
                ? new ContentsLineResult(entry, ContentsLineStatus.New, null)
                : new ContentsLineResult(entry, ContentsLineStatus.ExistingWork, existing));
        }

        return new ContentsComparison(lines, [.. bookWorks.Where(w => !matchedIds.Contains(w.Id))]);
    }

    // An equal title wins over a near one. Titles that differ only in case,
    // punctuation, spacing or a leading article are equal; NearTitleMatch leaves
    // those out on purpose, as it looks for misspellings.
    private static ComparisonWork? Find(ContentsEntry entry, IReadOnlyList<ComparisonWork> works, bool authorMustAgree)
    {
        var title = entry.Title.Trim();
        var normalised = DuplicateNormalization.Title(title);
        if (normalised.Length == 0) return null;

        var candidates = authorMustAgree
            ? works.Where(w => DuplicateNormalization.Author(w.Author) == DuplicateNormalization.Author(entry.Author)).ToList()
            : works;

        return candidates.FirstOrDefault(w => DuplicateNormalization.Title(w.Title) == normalised)
            ?? candidates.FirstOrDefault(w => NearTitleMatch.IsNear(title, entry.Author, w.Title, w.Author));
    }
}
