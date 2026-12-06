namespace BookTracker.Web.Services.Tidy;

/// <summary>The limits offered for a kind's first tidy-up run, shared by the
/// /tidy page and the API.</summary>
public static class TidyRunDefaults
{
    /// <summary>The book limit offered for a kind's first run: a pilot.</summary>
    public const int PilotBookLimit = 50;

    /// <summary>The dollar limit offered for a kind's first run.</summary>
    public const decimal FirstDollarLimit = 1.00m;
}
