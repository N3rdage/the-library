// Pages that have not moved into this app yet. Each opens the classic (Blazor)
// Bookcase. Delete an entry here when its page moves.
export interface ClassicLink {
  label: string;
  href: string;
}

export const classicLinks: readonly ClassicLink[] = [
  { label: 'Shelf order', href: '/shelf-order' },
  { label: 'Publishers', href: '/publishers' },
  { label: 'Genres', href: '/genres' },
  { label: 'Help', href: '/help' },
  { label: 'Manual', href: '/manual' },
  { label: 'Privacy', href: '/privacy' },
];
