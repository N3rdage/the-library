using BookTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Application.Genres;

/// <summary>The one cross-row Genre rule the entity can't see: <c>Genre.Name</c>
/// is unique, compared trimmed and case-insensitively (a unique index backs it).
/// Shared by <see cref="AddGenre"/> and <see cref="RenameGenre"/>; the entity has
/// already trimmed the name it is given.</summary>
internal static class GenreNameGuard
{
    public static Task<bool> IsTakenAsync(
        BookTrackerDbContext db, string trimmedName, int? excludeId, CancellationToken ct)
    {
        var lower = trimmedName.ToLower();
        return db.Genres.AnyAsync(
            g => g.Name.ToLower() == lower && (excludeId == null || g.Id != excludeId), ct);
    }

    public static string TakenMessage(string trimmedName) =>
        $"A genre named \"{trimmedName}\" already exists.";
}
