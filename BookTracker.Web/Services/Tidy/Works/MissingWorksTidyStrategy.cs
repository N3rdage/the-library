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
/// collections are expected to be uncertain and the confidence says so. The
/// payload is <see cref="MissingWorkPayload"/>, credited to the entry's author
/// or else the book's.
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

        for (var i = 0; i < suggestion.Entries.Count; i++)
        {
            var entry = suggestion.Entries[i];
            if (!seen.Add(MissingWorksSubject.NormalizeTitle(entry.Title))) continue;

            var author = string.IsNullOrWhiteSpace(entry.Author) ? book.Author : entry.Author;
            var authors = string.IsNullOrWhiteSpace(author) ? [] : new[] { author.Trim() };

            proposals.Add(new NewTidyProposal(
                TidyProposalKind.MissingWorks,
                MissingWorksSubject.Key(bookId, entry.Title),
                Truncate(book.Title, TidyProposal.SubjectLabelMaxLength),
                current,
                Truncate(Proposed(entry.Title, authors, entry.Year), TidyProposal.ValueMaxLength),
                MissingWorkPayload.Serialize(new MissingWorkPayload(entry.Title, authors, entry.Year)),
                Reason(i + 1, suggestion.Entries.Count, entry.Note, suggestion.Reasoning),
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

    private static string Reason(int n, int m, string? note, string reasoning)
    {
        var text = $"Entry {n} of {m} in the proposed contents. ";
        text += string.IsNullOrWhiteSpace(note) ? reasoning : note;
        return Truncate(string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), TidyProposal.ReasonMaxLength);
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
