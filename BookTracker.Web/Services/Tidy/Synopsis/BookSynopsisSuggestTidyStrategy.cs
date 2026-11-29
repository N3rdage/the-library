using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy.Synopsis;

/// <summary>
/// The <see cref="TidyProposalKind.BookSynopsisSuggest"/> strategy: for a book
/// with no synopsis that is plausibly particular as an object (several works,
/// or one work under another title), asks the AI to say in a few spoiler-free
/// sentences what the book gathers and why it exists, from its own knowledge,
/// or to say it does not know the book, and proposes what it wrote.
///
/// Order: <see cref="GetBookSynopsisSuggestCandidates"/>, by book id; a book
/// with a waiting or rejected proposal is left out there.
///
/// Examine: one <see cref="IAIAssistantService.SuggestBookSynopsisAsync"/>
/// call, given the facts <see cref="GetBookSynopsisSuggestFacts"/> reads; none
/// when the book is gone or no longer a candidate. No proposal when the answer
/// is unusable (a warning is logged), says the model does not know the book,
/// or is over <see cref="SynopsisRules.MaxLength"/> characters. The proposal's
/// subject is the book (<see cref="BookSynopsisSubject"/>), its proposed value
/// the text cut to the value limit, its payload the full text and its basis
/// (<see cref="BookSynopsisSuggestPayload"/>), its reason the basis note, and
/// its confidence <see cref="Confidence"/>.
/// </summary>
public sealed class BookSynopsisSuggestTidyStrategy(
    IDispatcher dispatcher,
    IAIAssistantService ai,
    ILogger<BookSynopsisSuggestTidyStrategy> logger) : ITidyStrategy
{
    public const int Confidence = 60;

    public TidyProposalKind Kind => TidyProposalKind.BookSynopsisSuggest;

    public Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct) =>
        dispatcher.Query(new GetBookSynopsisSuggestCandidates(), ct);

    public async Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookSynopsisSuggestFacts(bookId), ct);
        if (book is null) return [];

        var answer = await ai.SuggestBookSynopsisAsync(book, ct);
        if (answer is null)
        {
            logger.LogWarning("Book synopsis suggestion got an unusable answer for book {BookId}; no proposal.", bookId);
            return [];
        }
        if (!answer.IsKnown || string.IsNullOrWhiteSpace(answer.Synopsis)) return [];

        var text = answer.Synopsis.Trim();
        if (text.Length > SynopsisRules.MaxLength)
        {
            logger.LogWarning("Book synopsis suggestion for book {BookId} is over {Max} characters; no proposal.",
                bookId, SynopsisRules.MaxLength);
            return [];
        }

        return
        [
            new NewTidyProposal(
                TidyProposalKind.BookSynopsisSuggest,
                BookSynopsisSubject.Key(bookId),
                Truncate(book.Title, TidyProposal.SubjectLabelMaxLength),
                "",
                Truncate(text, TidyProposal.ValueMaxLength),
                BookSynopsisSuggestPayload.Serialize(new BookSynopsisSuggestPayload(bookId, text)),
                Truncate(SynopsisSuggestPayload.ModelKnowledgeNote, TidyProposal.ReasonMaxLength),
                Confidence),
        ];
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
