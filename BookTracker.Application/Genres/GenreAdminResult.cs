namespace BookTracker.Application.Genres;

/// <summary>Shared result for the genre admin write commands (<see cref="AddGenre"/>,
/// <see cref="RenameGenre"/>, <see cref="MergeGenre"/>, <see cref="DeleteGenre"/>).
/// Carries the success toast text or the user-facing reason the command was
/// refused (a blank or taken name, a circular hierarchy, a genre still in use,
/// a genre that no longer exists).</summary>
public record GenreAdminResult(bool Success, string? SuccessMessage, string? ErrorMessage)
{
    public static GenreAdminResult Ok(string message) => new(true, message, null);
    public static GenreAdminResult Error(string message) => new(false, null, message);
    public static GenreAdminResult NotFound => Error("That genre no longer exists.");
}
