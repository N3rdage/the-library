using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Synopsis;

/// <summary>
/// The <see cref="TidyProposalKind.WorkSynopsisTidy"/> strategy: for a work
/// whose catalogue synopsis looks messy, asks the AI for a lightly edited,
/// short, clean, spoiler-free version and proposes it with the text it
/// replaces. Hand-typed (Manual) and AI text is never looked at, and neither is
/// a work that already has a waiting proposal or a rejected one while its
/// synopsis is still from a catalogue (the queries leave it out, so a rejected
/// suggestion is not paid for again).
///
/// Order: the first live book (lowest id) of each work
/// <see cref="GetSynopsisTidyCandidates"/> returns whose text
/// <see cref="SynopsisMessRules"/> flags, by book id, each book once. A work in
/// several books is examined through its first book only.
///
/// Examine: of the book's catalogue-synopsis works whose first book it is
/// (<see cref="GetBookSynopsisTidy"/>), the first in work order whose text the
/// rules flag; none when there is no such work. One
/// <see cref="IAIAssistantService.TidySynopsisAsync"/> call, given the work's
/// title, lead author and its text after <see cref="SynopsisCleaner"/> (so
/// leftover markup never reaches the model). Only that one work per book is
/// asked about, keeping to the runner's one call per examine; a later messy
/// work in the same book waits for a run after the first's text is no longer
/// flagged. No proposal when the answer is unusable (a warning is logged),
/// says the text is fine, is the stored text again, or is over
/// <see cref="SynopsisRules.MaxLength"/> characters. The proposal's subject is
/// the work (<see cref="SynopsisLookupSubject"/>), its current and proposed
/// values the two texts cut to the value limit, its payload both full texts
/// (<see cref="SynopsisTidyPayload"/>), and its confidence
/// <see cref="Confidence"/>.
/// </summary>
public sealed class WorkSynopsisTidyStrategy(
    IDispatcher dispatcher,
    IAIAssistantService ai,
    ILogger<WorkSynopsisTidyStrategy> logger) : ITidyStrategy
{
    public const int Confidence = 70;

    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisTidy;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var candidates = await dispatcher.Query(new GetSynopsisTidyCandidates(), ct);
        return candidates
            .Where(c => SynopsisMessRules.LooksMessy(c.Synopsis))
            .Select(c => c.FirstBookId)
            .Distinct()
            .Order()
            .ToList();
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookSynopsisTidy(bookId), ct);
        if (book is null) return [];

        var work = book.Works.FirstOrDefault(w =>
            w.Source is SynopsisSource.OpenLibrary or SynopsisSource.GoogleBooks or SynopsisSource.Trove
            && SynopsisMessRules.LooksMessy(w.Synopsis));
        if (work is null) return [];

        var issues = SynopsisMessRules.Check(work.Synopsis);
        var input = SynopsisCleaner.Clean(work.Synopsis) ?? work.Synopsis;

        var answer = await ai.TidySynopsisAsync(work.Title, work.Author ?? "", input, ct);
        if (answer is null)
        {
            logger.LogWarning("Synopsis tidy-up got an unusable answer for work {WorkId} of book {BookId}; no proposal.",
                work.WorkId, bookId);
            return [];
        }
        if (answer.IsFine || string.IsNullOrWhiteSpace(answer.Synopsis)) return [];

        var text = answer.Synopsis.Trim();
        if (string.Equals(text, work.Synopsis.Trim(), StringComparison.Ordinal)) return [];
        if (text.Length > SynopsisRules.MaxLength)
        {
            logger.LogWarning("Synopsis tidy-up answer for work {WorkId} of book {BookId} is over {Max} characters; no proposal.",
                work.WorkId, bookId, SynopsisRules.MaxLength);
            return [];
        }

        var label = book.Works.Count > 1 || !string.Equals(work.Title, book.Title, StringComparison.Ordinal)
            ? $"{book.Title}: {work.Title}"
            : book.Title;

        return
        [
            new NewTidyProposal(
                TidyProposalKind.WorkSynopsisTidy,
                SynopsisLookupSubject.Key(work.WorkId),
                Truncate(label, TidyProposal.SubjectLabelMaxLength),
                Truncate(work.Synopsis.Trim(), TidyProposal.ValueMaxLength),
                Truncate(text, TidyProposal.ValueMaxLength),
                SynopsisTidyPayload.Serialize(new SynopsisTidyPayload(work.WorkId, work.Synopsis, text)),
                Reason(issues, work.Source, answer.Reason),
                Confidence),
        ];
    }

    private static string Reason(IReadOnlyList<SynopsisMess> issues, SynopsisSource source, string? reasoning)
    {
        var found = issues.Select(SynopsisMessRules.Describe).ToList();
        var text = found.Count == 0 ? "" : $"The {SourceName(source)} text has {string.Join(", ", found)}. ";
        text += string.IsNullOrWhiteSpace(reasoning) ? "Tidied by the AI." : reasoning.Trim();
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Truncate(text, TidyProposal.ReasonMaxLength);
    }

    private static string SourceName(SynopsisSource source) => source switch
    {
        SynopsisSource.OpenLibrary => "Open Library",
        SynopsisSource.GoogleBooks => "Google Books",
        _ => "Trove",
    };

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
