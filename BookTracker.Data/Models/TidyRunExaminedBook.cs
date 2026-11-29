namespace BookTracker.Data.Models;

// One book a tidy-up run has examined, recorded with the run's progress so a
// run picked up again skips exactly the books it has already examined and paid
// for, whatever the library did in between. One row per (TidyRunId, BookId);
// deleted with its run.
//
// No FK to the Book: the record outlives a deleted book, and it is bookkeeping
// like AiUsage and CoverMirrorState, so a row never bumps Book.UpdatedAt. The
// setters are private and EF materialises through them.
public class TidyRunExaminedBook
{
    // EF materialisation.
    private TidyRunExaminedBook() { }

    public TidyRunExaminedBook(int tidyRunId, int bookId)
    {
        TidyRunId = tidyRunId;
        BookId = bookId;
    }

    public int TidyRunId { get; private set; }

    public int BookId { get; private set; }
}
