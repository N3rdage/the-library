using System.ComponentModel.DataAnnotations;

namespace BookTracker.Data.Models;

public class Tag
{
    public int Id { get; set; }

    public const int NameMaxLength = 100;

    [Required, MaxLength(NameMaxLength)]
    public string Name { get; set; } = string.Empty;

    /// <summary>EF fills it; written from the Book side through <see cref="Book.AddTag"/>.</summary>
    public IReadOnlyCollection<Book> Books => _books;
    private readonly List<Book> _books = [];
}
