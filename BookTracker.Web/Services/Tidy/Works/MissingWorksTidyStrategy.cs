using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Works;

/// <summary>
/// The <see cref="TidyProposalKind.MissingWorks"/> strategy: one suggestion
/// per work a book seems to contain and does not yet list, so each can be
/// accepted or rejected on its own with its own confidence.
///
/// Order: the books <see cref="GetMissingWorksCandidates"/> returns (two or
/// more works, or a collection word in the title or subtitle), by id.
///
/// Examine: one <c>SuggestContentsAsync</c> call per book. Every entry whose
/// normalised title is not already on the book (the first of any repeats in
/// the answer) becomes a proposal, however low its confidence, since obscure
/// collections are expected to be uncertain and the confidence says so. A work
/// on the book that no entry matches exactly and whose title is near the entry's
/// (<see cref="NearTitleMatch"/>) is taken to be that entry misspelt: the
/// proposal corrects its title instead of adding the work, and each work is
/// corrected by at most one entry. The payload is <see cref="MissingWorkPayload"/>,
/// credited to the entry's author or else the book's.
/// </summary>
public sealed class MissingWorksTidyStrategy(IDispatcher dispatcher, IAIAssistantService ai) : ITidyStrategy
{
    public TidyProposalKind Kind => TidyProposalKind.MissingWorks;

    public Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) =>
        dispatcher.Query(new GetMissingWorksCandidates(), ct);

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookContents(bookId), ct);
        if (book is null || book.Works.Count == 0) return [];

        var suggestion = await ai.SuggestContentsAsync(
            book.Title, book.Author, book.Subtitle, book.Works.Select(w => w.Title).ToList(), ct);

        var seen = book.Works.Select(w => MissingWorksSubject.NormalizeTitle(w.Title)).ToHashSet();
        var current = Truncate(string.Join("; ", book.Works.Select(w => w.Title)), TidyProposal.ValueMaxLength);
        var proposals = new List<NewTidyProposal>();

        var exact = suggestion.Entries.Select(e => MissingWorksSubject.NormalizeTitle(e.Title)).ToHashSet();
        var claimed = book.Works
            .Where(w => exact.Contains(MissingWorksSubject.NormalizeTitle(w.Title)))
            .Select(w => w.WorkId)
            .ToHashSet();

        for (var i = 0; i < suggestion.Entries.Count; i++)
        {
            var entry = suggestion.Entries[i];
            if (!seen.Add(MissingWorksSubject.NormalizeTitle(entry.Title))) continue;

            var author = string.IsNullOrWhiteSpace(entry.Author) ? book.Author : entry.Author;
            var authors = string.IsNullOrWhiteSpace(author) ? [] : new[] { author.Trim() };

            var misspelt = book.Works.FirstOrDefault(w =>
                !claimed.Contains(w.WorkId)
                && NearTitleMatch.IsNear(entry.Title, author, w.Title, w.Authors.FirstOrDefault()));
            if (misspelt is not null) claimed.Add(misspelt.WorkId);

            // An add beside a near title whose work another entry has already
            // claimed is a different work, and says so for the applier.
            bool? distinct = misspelt is null && book.Works.Any(w =>
                NearTitleMatch.IsNear(entry.Title, author, w.Title, w.Authors.FirstOrDefault())) ? true : null;

            var proposed = misspelt is null
                ? Proposed(entry.Title, authors, entry.Year)
                : $"Correct the title: \"{misspelt.Title.Trim()}\" to \"{entry.Title.Trim()}\"";
            var payload = new MissingWorkPayload(entry.Title, authors, entry.Year, misspelt?.WorkId, misspelt?.Title, distinct);

            proposals.Add(new NewTidyProposal(
                TidyProposalKind.MissingWorks,
                MissingWorksSubject.Key(bookId, entry.Title),
                Truncate(book.Title, TidyProposal.SubjectLabelMaxLength),
                current,
                Truncate(proposed, TidyProposal.ValueMaxLength),
                MissingWorkPayload.Serialize(payload),
                Reason(i + 1, suggestion.Entries.Count, entry.Note, suggestion.Reasoning, misspelt?.Title),
                entry.Confidence));
        }

        return proposals;
    }

    private static string Proposed(string title, string[] authors, int? year)
    {
        var text = $"Add \"{title.Trim()}\"";
        if (authors.Length > 0) text += $" by {string.Join(", ", authors)}";
        if (year is not null) text += $" ({year})";
        return text;
    }

    private static string Reason(int n, int m, string? note, string reasoning, string? misspeltTitle)
    {
        var text = $"Entry {n} of {m} in the proposed contents. ";
        if (misspeltTitle is not null)
            text += $"The book has \"{misspeltTitle.Trim()}\", which looks like the same work misspelt. ";
        text += string.IsNullOrWhiteSpace(note) ? reasoning : note;
        return Truncate(string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), TidyProposal.ReasonMaxLength);
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
