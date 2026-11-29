using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Synopsis;

/// <summary>
/// The <see cref="TidyProposalKind.WorkSynopsisSuggest"/> strategy: for a work
/// with no synopsis, asks the AI to write a short, spoiler-free one from its
/// own knowledge, or to say it does not know the work, and proposes what it
/// wrote. A work that already has a waiting proposal, or a rejected one, is not
/// looked at (the queries leave it out, so a rejected suggestion is not paid
/// for again).
///
/// Order: the first live book (lowest id) of each work
/// <see cref="GetSynopsisSuggestCandidates"/> returns, by book id, each book
/// once. A work in several books is examined through its first book only.
///
/// Examine: the first, in work order, of the book's no-synopsis works whose
/// first book it is (<see cref="GetBookSynopsisSuggest"/>); none when there is
/// no such work. One <see cref="IAIAssistantService.SuggestSynopsisAsync"/>
/// call, given the facts the library holds. Only that one work per book is
/// asked about, keeping to the runner's one call per examine; a later work in
/// the same book waits for a run after the first has a synopsis or a decided
/// proposal. No proposal when the answer is unusable (a warning is logged),
/// says the model does not know the work, or is over
/// <see cref="SynopsisRules.MaxLength"/> characters. The proposal's subject is
/// the work (<see cref="SynopsisLookupSubject"/>), its proposed value the text
/// cut to the value limit, its payload the full text and its basis
/// (<see cref="SynopsisSuggestPayload"/>), its reason the basis note, and its
/// confidence <see cref="Confidence"/>.
/// </summary>
public sealed class WorkSynopsisSuggestTidyStrategy(
    IDispatcher dispatcher,
    IAIAssistantService ai,
    ILogger<WorkSynopsisSuggestTidyStrategy> logger) : ITidyStrategy
{
    public const int Confidence = 60;

    public TidyProposalKind Kind => TidyProposalKind.WorkSynopsisSuggest;

    public async Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct)
    {
        var candidates = await dispatcher.Query(new GetSynopsisSuggestCandidates(), ct);
        return candidates
            .Select(c => c.FirstBookId)
            .Distinct()
            .Order()
            .ToList();
    }

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookSynopsisSuggest(bookId), ct);
        var work = book?.Works.FirstOrDefault();
        if (book is null || work is null) return [];

        var answer = await ai.SuggestSynopsisAsync(work, ct);
        if (answer is null)
        {
            logger.LogWarning("Synopsis suggestion got an unusable answer for work {WorkId} of book {BookId}; no proposal.",
                work.WorkId, bookId);
            return [];
        }
        if (!answer.IsKnown || string.IsNullOrWhiteSpace(answer.Synopsis)) return [];

        var text = answer.Synopsis.Trim();
        if (text.Length > SynopsisRules.MaxLength)
        {
            logger.LogWarning("Synopsis suggestion for work {WorkId} of book {BookId} is over {Max} characters; no proposal.",
                work.WorkId, bookId, SynopsisRules.MaxLength);
            return [];
        }

        var label = book.Works.Count > 1 || !string.Equals(work.Title, book.Title, StringComparison.Ordinal)
            ? $"{book.Title}: {work.Title}"
            : book.Title;

        return
        [
            new NewTidyProposal(
                TidyProposalKind.WorkSynopsisSuggest,
                SynopsisLookupSubject.Key(work.WorkId),
                Truncate(label, TidyProposal.SubjectLabelMaxLength),
                "",
                Truncate(text, TidyProposal.ValueMaxLength),
                SynopsisSuggestPayload.Serialize(new SynopsisSuggestPayload(work.WorkId, text)),
                Truncate(SynopsisSuggestPayload.ModelKnowledgeNote, TidyProposal.ReasonMaxLength),
                Confidence),
        ];
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
