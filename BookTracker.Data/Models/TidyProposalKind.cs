namespace BookTracker.Data.Models;

// What an AI tidy-up proposal, and the run that made it, is about. Stored as
// int; the number is part of every stored fingerprint, so a value keeps its
// number for good.
public enum TidyProposalKind
{
    BookGenres = 0,
    GenreMerge = 1,
    GenreRename = 2,
    MissingWorks = 3,
    Cover = 4,
    WorkSynopsisLookup = 5,
    WorkSynopsisTidy = 6,
    WorkSynopsisSuggest = 7,
    BookSynopsisSuggest = 8,
    AuthorGenreSpread = 9,
}
