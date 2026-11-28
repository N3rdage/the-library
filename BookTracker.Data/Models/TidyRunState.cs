namespace BookTracker.Data.Models;

// How a tidy-up run stands: still going, through its books, stopped at a limit
// or by hand (TidyRun.StopReason says which), or ended by an error. Stored as
// int.
public enum TidyRunState
{
    Running = 0,
    Finished = 1,
    Stopped = 2,
    Failed = 3,
}
