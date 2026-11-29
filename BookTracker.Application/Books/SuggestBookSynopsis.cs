using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Books;

/// <summary>Fills a Book's empty synopsis with an AI-written suggestion,
/// recorded as Ai, through <see cref="Book.SuggestSynopsis"/>. Throws
/// <see cref="NotFoundException"/> when the Book is gone (deleted or
/// soft-deleted), and <see cref="DomainRuleException"/> when it has gained a
/// synopsis since the suggestion was made (<see cref="Gained"/>) or the text
/// is blank.</summary>
public sealed record SuggestBookSynopsis(int BookId, string Text) : ICommand;

public sealed class SuggestBookSynopsisHandler(IDbContextFactory<BookTrackerDbContext> dbFactory)
    : ICommandHandler<SuggestBookSynopsis>
{
    public const string Gained = "This book has gained a synopsis since the suggestion was made, so it was left alone.";

    public async Task HandleAsync(SuggestBookSynopsis command, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var book = await db.Books.FirstOrDefaultAsync(b => b.Id == command.BookId, ct)
            ?? throw new NotFoundException($"Book {command.BookId} not found.");

        if (book.Synopsis is not null || book.SynopsisSource != SynopsisSource.None)
            throw new DomainRuleException(Gained);

        book.SuggestSynopsis(command.Text);

        await db.SaveChangesAsync(ct);
    }
}
