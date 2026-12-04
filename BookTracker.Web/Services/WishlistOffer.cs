using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Wishlist;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services;

public enum WishlistOfferOutcome { Added, AlreadyOnWishlist, NotAdded }

// The wishlist offer made after a copy is lost or damaged, shared by the Blazor
// book detail page's view model and the Vue page's endpoint.
public static class WishlistOffer
{
    /// <summary>Adds the book to the wishlist at medium priority, with the
    /// edition's ISBN and the book's cover, unless an entry for that ISBN or
    /// that title and author is already there.</summary>
    public static async Task<WishlistOfferOutcome> AddAsync(
        IDispatcher dispatcher, BookDetail book, EditionDetail edition, CancellationToken ct = default)
    {
        // The wishlist stores a normalised author, so the duplicate check asks with the same one.
        var author = WishlistItem.NormaliseAuthor(book.Works.FirstOrDefault()?.AuthorName);
        var duplicate = edition.Isbn is { } isbn
            && (await dispatcher.Query(new GetWishlistDuplicate(isbn), ct)).WishlistedItemId is not null;
        if (duplicate || await dispatcher.Query(new GetWishlistItemExists(book.Title, author), ct))
            return WishlistOfferOutcome.AlreadyOnWishlist;

        await dispatcher.Send(new AddWishlistItem(
            book.Title, author, WishlistPriority.Medium,
            edition.Isbn is { } code ? [code] : [],
            book.CoverUrl ?? edition.CoverUrl), ct);
        return WishlistOfferOutcome.Added;
    }
}
