using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using AuthorResolver = BookTracker.Application.Authors.AuthorResolver;
using SeriesAggregate = BookTracker.Data.Models.Series;

namespace BookTracker.Application.Series;

/// <summary>Adds a numbered set (volumes 1-22 of a series) in one save: for each
/// volume the series does not already hold, a Book titled "series, Volume n"
/// with that series order, one Work with the contributors, one Edition without
/// an ISBN and one Copy. A new series is created with the range's highest volume
/// as its expected count unless one is given; an existing series is left as it
/// is. Returns the series id and the number of books added. Throws
/// <see cref="DomainRuleException"/> (nothing written) on unreadable range text,
/// no usable contributor, a role other than Author or Editor, a title that would
/// be too long, a set with nothing left to add, or a new name that is taken.</summary>
public sealed record AddBookSet(
    int? SeriesId,
    string? SeriesName,
    SeriesType SeriesType,
    int? ExpectedCount,
    IReadOnlyList<ContributorInput> Contributors,
    string? PublisherName,
    BookFormat Format,
    BookCondition Condition,
    string? CoverUrl,
    BookCategory Category,
    string Range) : ICommand<AddBookSetResult>;

public sealed record AddBookSetResult(int SeriesId, int Added);

public sealed class AddBookSetHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<AddBookSet, AddBookSetResult>
{
    public async Task<AddBookSetResult> HandleAsync(AddBookSet command, CancellationToken ct = default)
    {
        var volumes = VolumeRange.Parse(command.Range);
        var people = command.Contributors.Where(c => !string.IsNullOrWhiteSpace(c.Name)).ToList();
        if (people.Count == 0)
            throw new DomainRuleException("At least one author or editor is required.");
        if (people.Any(c => c.Role is not (AuthorRole.Author or AuthorRole.Editor)))
            throw new DomainRuleException("A set's contributors can be authors or editors.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var target = await BookSetTarget.ResolveAsync(db, command.SeriesId, command.SeriesName, track: true, ct);

        var existing = target.SeriesId is int id
            ? await BookSetTarget.ExistingVolumesAsync(db, id, volumes, ct)
            : [];
        var toAdd = volumes.Except(existing).ToList();
        if (toAdd.Count == 0)
            throw new DomainRuleException("The series already holds every one of those volumes.");
        if (BookSetTarget.TitleFor(target.Name, toAdd[^1]).Length > Book.TitleMaxLength)
            throw new DomainRuleException("The series name is too long to build volume titles from.");

        var series = target.Existing
            ?? SeriesAggregate.Create(
                target.Name, null, command.SeriesType, command.ExpectedCount ?? volumes[^1], null);
        if (target.Existing is null) db.Series.Add(series);

        // Resolve each person once: every volume's Work shares the same Author rows.
        var resolved = await AuthorResolver.FindOrCreateAllAsync(people.Select(c => c.Name), db, ct);
        var byName = resolved.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        var authors = people.Where(c => c.Role == AuthorRole.Author)
            .Select(c => byName[c.Name.Trim()]).Distinct().ToList();
        var editors = people.Where(c => c.Role == AuthorRole.Editor)
            .Select(c => (Person: byName[c.Name.Trim()], c.Role)).DistinctBy(c => c.Person).ToList();
        var publisher = await PublisherResolver.ResolveAsync(db, command.PublisherName, ct);

        foreach (var volume in toAdd)
        {
            var title = BookSetTarget.TitleFor(target.Name, volume);
            var book = Book.Create(title, command.Category, BookStatus.Unread, 0, null, command.CoverUrl);
            book.AddEdition(
                null, command.Format, null, null, DatePrecision.Day, command.CoverUrl, publisher, command.Condition);
            Work.Create(book, title, null, null, DatePrecision.Day, authors, editors);
            book.AssignToSeries(series, volume, null);
            db.Books.Add(book);
        }

        await SeriesNameGuard.SaveTranslatingDuplicateAsync(db, target.Name, excludeId: null, ct);
        return new AddBookSetResult(series.Id, toAdd.Count);
    }
}
