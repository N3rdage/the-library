namespace BookTracker.Data.Models;

// Where a tidy-up proposal stands. Stored as int; Waiting is 0, and the
// filtered unique index on TidyProposals names that number. Moved on only
// through TidyProposal.Accept and TidyProposal.Reject.
public enum TidyProposalState
{
    Waiting = 0,
    Accepted = 1,
    Rejected = 2,
}
