namespace BookTracker.Application.Duplicates;

/// <summary>What the user decides about an active pair of books.</summary>
public enum BookPairOutcome
{
    /// <summary>Delete one book; the other stays.</summary>
    CapturedTwice,
    /// <summary>One book, one edition, two copies.</summary>
    SameBookTwoCopies,
    /// <summary>One book with the editions kept apart.</summary>
    DifferentEditions,
    /// <summary>Dismiss the pair.</summary>
    NotSameBook
}

/// <summary>The one line shown before the user confirms a book-pair outcome.</summary>
public static class BookPairDescriptions
{
    private const string MergeFillsIn =
        "The other book's works and tags are added, and its notes, cover, synopsis, rating and series fill any of those the kept book has blank.";

    public static string Describe(BookPairOutcome outcome, DuplicateBookView survivor, DuplicateBookView other)
    {
        var plan = BookPairPlan.For(survivor, other);
        return outcome switch
        {
            BookPairOutcome.CapturedTwice =>
                $"Deletes the other book (id {other.Id}, {Plural(other.EditionCount, "edition")}, {Plural(other.CopyCount, "copy", "copies")}) and keeps “{survivor.Title}” as it is.",
            BookPairOutcome.SameBookTwoCopies => $"{DescribeSameBook(survivor, other, plan)} {MergeFillsIn}",
            BookPairOutcome.DifferentEditions =>
                $"Keeps “{survivor.Title}” and moves the other book's {Plural(other.EditionCount, "edition")} onto it as separate editions"
                + (plan.Dismissals.Count == 0
                    ? "."
                    : $"; {Plural(plan.Dismissals.Count, "pair")} that look alike will be marked as different so they are not flagged again.")
                + $" {MergeFillsIn}",
            _ => "Marks the pair as not the same book; both stay as they are. You can un-ignore it later."
        };
    }

    private static string DescribeSameBook(DuplicateBookView survivor, DuplicateBookView other, BookPairPlan plan)
    {
        if (plan.Merges.Count == 0)
        {
            return $"Keeps “{survivor.Title}”. None of the other book's {Plural(other.EditionCount, "edition")} is the same printing as one of its editions, "
                + "so they all move across and stay separate.";
        }

        var winnerEditions = survivor.Editions.ToDictionary(e => e.Id);
        var loserEditions = other.Editions.ToDictionary(e => e.Id);
        var copies = plan.Merges.Sum(m => winnerEditions[m.WinnerEditionId].CopyLabels.Count + loserEditions[m.LoserEditionId].CopyLabels.Count);
        var separate = other.Editions.Count - plan.Merges.Count;
        var line = $"Keeps “{survivor.Title}”; its {plan.Merges.Count} edition{(plan.Merges.Count == 1 ? "" : "s")} and the other's {Plural(plan.Merges.Count, "edition")} "
            + $"become {(plan.Merges.Count == 1 ? "one edition" : $"{plan.Merges.Count} editions")} with {Plural(copies, "copy", "copies")}.";
        return separate == 0
            ? line
            : $"{line} {Plural(separate, "edition")} stay{(separate == 1 ? "s" : "")} separate because {(separate == 1 ? "it is a different printing" : "they are different printings")}.";
    }

    internal static string Plural(int count, string singular, string? plural = null) =>
        $"{count} {(count == 1 ? singular : plural ?? singular + "s")}";
}
