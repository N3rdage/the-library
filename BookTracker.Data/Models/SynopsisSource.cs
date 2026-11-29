namespace BookTracker.Data.Models;

// Where a Work's or Book's synopsis came from, shown quietly beside the text.
// Stored as int; None is 0 so rows without a synopsis read as None. Written
// only through SynopsisRules.Normalise via Work.SetSynopsis / ReviseSynopsis and
// their Book equivalents.
public enum SynopsisSource
{
    None = 0,
    OpenLibrary = 1,
    GoogleBooks = 2,
    Trove = 3,
    Ai = 4,
    Manual = 5,
}
