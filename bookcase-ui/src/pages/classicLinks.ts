// Pages that have not moved into this app yet. Each opens the classic (Blazor)
// Bookcase. Delete an entry here when its page moves.
export interface ClassicLink {
  label: string;
  href: string;
}

export const classicLinks: readonly ClassicLink[] = [
  { label: 'Library', href: '/books' },
  { label: 'Bulk add', href: '/books/bulk-add' },
  { label: 'Series', href: '/series' },
  { label: 'Shelf order', href: '/shelf-order' },
  { label: 'Authors', href: '/authors' },
  { label: 'Publishers', href: '/publishers' },
  { label: 'Genres', href: '/genres' },
  { label: 'Wishlist', href: '/wishlist' },
  { label: 'On loan', href: '/loans' },
  { label: 'AI Assistant', href: '/assistant' },
  { label: 'Tidy-up', href: '/tidy' },
  { label: 'Duplicates', href: '/duplicates' },
];
