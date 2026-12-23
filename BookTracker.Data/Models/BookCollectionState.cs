namespace BookTracker.Data.Models;

// Whether a Book is a collection (several Works under one cover), as far as
// anyone has said. Stored as int; NothingSaid is 0 so books with nothing
// recorded read as such. Suspected is set only by Book.FlagAsSuspectedCollection
// (a guess, never over a state Drew chose); NotVerified, Verified and
// NotACollection are Drew's choices, set through Book.SetCollectionState from
// any state. A book in NothingSaid or Suspected that gains a second Work moves
// to NotVerified (Book.AttachWork).
public enum BookCollectionState
{
    NothingSaid = 0,
    Suspected = 1,
    NotVerified = 2,
    Verified = 3,
    NotACollection = 4,
}
