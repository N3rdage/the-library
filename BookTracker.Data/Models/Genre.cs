using System.ComponentModel.DataAnnotations;

namespace BookTracker.Data.Models;

public class Genre
{
    public const int NameMaxLength = 100;

    private Genre() { }

    public int Id { get; set; }

    [Required, MaxLength(NameMaxLength)]
    public string Name { get; private set; } = string.Empty;

    public int? ParentGenreId { get; private set; }
    public Genre? ParentGenre { get; private set; }
    /// <summary>EF fills it from each child's <see cref="ParentGenreId"/>; <see cref="MoveUnder"/>
    /// keeps it in step with the child's side.</summary>
    public IReadOnlyCollection<Genre> Children => _children;
    private readonly List<Genre> _children = [];

    /// <summary>EF fills it; written from the Work side through <see cref="Work.SetGenres"/>.</summary>
    public IReadOnlyCollection<Work> Works => _works;
    private readonly List<Work> _works = [];

    // --- Aggregate behaviour -------------------------------------------------
    // The entity owns its name rule (required, trimmed, at most 100 characters)
    // and the shape of the hierarchy (no genre under itself or its own
    // descendant). The ancestor walks follow ParentGenre, so a caller loads the
    // genres whose chain it needs. Name uniqueness is a cross-row rule and
    // stays in the handlers (AddGenre, RenameGenre).

    /// <summary>Creates a genre with the trimmed name, under <paramref name="parent"/>
    /// when one is given.</summary>
    public static Genre Create(string name, Genre? parent = null)
    {
        var genre = new Genre();
        genre.Rename(name);
        genre.MoveUnder(parent);
        return genre;
    }

    /// <summary>Sets the trimmed name. Name is required and at most
    /// <see cref="NameMaxLength"/> characters; uniqueness is the caller's check.</summary>
    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("Genre name is required.");
        var trimmed = name.Trim();
        if (trimmed.Length > NameMaxLength)
            throw new DomainRuleException($"Genre name can be at most {NameMaxLength} characters.");
        Name = trimmed;
    }

    /// <summary>Puts this genre under <paramref name="parent"/>, or at the top
    /// level when it is null. Refuses a parent that is this genre or one of its
    /// descendants, which would make the hierarchy circular. Sets the navigation
    /// as well as the key so an unsaved parent is linked when the graph is inserted.</summary>
    public void MoveUnder(Genre? parent)
    {
        if (parent is not null && (parent == this || parent.IsDescendantOf(this)))
            throw new DomainRuleException(
                $"\"{Name}\" can't go under \"{parent.Name}\": that would put it inside itself.");
        ParentGenre?._children.Remove(this);
        ParentGenre = parent;
        // An unsaved parent has no key yet; leaving the key null lets EF fill
        // it from the navigation on insert instead of writing a 0.
        ParentGenreId = parent is null || parent.Id == 0 ? null : parent.Id;
        if (parent is not null && !parent._children.Contains(this)) parent._children.Add(this);
    }

    /// <summary>True when <paramref name="ancestor"/> sits somewhere above this
    /// genre in the hierarchy.</summary>
    public bool IsDescendantOf(Genre ancestor)
    {
        for (var g = ParentGenre; g is not null; g = g.ParentGenre)
        {
            if (g == ancestor) return true;
        }
        return false;
    }

    /// <summary>Folds this genre into <paramref name="target"/> ahead of this
    /// genre's deletion: each of <paramref name="works"/> (the works carrying
    /// this genre) swaps it for the target through <see cref="Work.SetGenres"/>,
    /// keeping its other genres and its order and never linking the target
    /// twice, and each child moves under the target. Refuses a merge into this
    /// genre itself or into one of its descendants.</summary>
    public void MergeInto(Genre target, IReadOnlyList<Work> works)
    {
        if (target == this)
            throw new DomainRuleException("A genre can't be merged into itself.");
        if (target.IsDescendantOf(this))
            throw new DomainRuleException(
                $"\"{Name}\" can't be merged into \"{target.Name}\", which sits under it.");

        foreach (var work in works)
        {
            work.SetGenres(work.Genres
                .Select(g => g == this ? target : g)
                .Distinct()
                .ToList());
        }

        foreach (var child in _children.ToList())
        {
            child.MoveUnder(target);
        }
    }
}
