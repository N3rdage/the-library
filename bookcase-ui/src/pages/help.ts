// The Help page's content: where each page is, and what the main ideas mean.
// `route` is the Vue route name; `manualId` is the manual section its "More" link opens.
export interface HelpSurface {
  name: string;
  route: string;
  summary: string;
  manualId: string;
}

export interface HelpConcept {
  term: string;
  meaning: string;
}

export const helpSurfaces: readonly HelpSurface[] = [
  { name: 'Home', route: 'home', summary: 'A summary of your library: totals, loans due back, and your top authors and genres.', manualId: 'home' },
  { name: 'Library', route: 'library', summary: 'Lists every book so you can find one, change its status or rating, and open its page.', manualId: 'library' },
  { name: 'Add book', route: 'add', summary: 'Records one book with its first edition and copy, after an ISBN lookup or by hand.', manualId: 'add-book' },
  { name: 'Bulk add', route: 'bulk-add', summary: 'Captures a pile of books by ISBN, then gives you a grid to confirm.', manualId: 'bulk-add' },
  { name: 'Series', route: 'series', summary: 'Lists every series and collection, with progress towards the expected count.', manualId: 'series' },
  { name: 'Shelf order', route: 'shelf-order', summary: 'A plain list, by genre then author, to read at the bookcase or print.', manualId: 'shelf-order' },
  { name: 'Authors', route: 'authors', summary: 'Lists every author with counts, lets you link pen names to the real author, and deletes authors nothing uses.', manualId: 'authors' },
  { name: 'Publishers', route: 'publishers', summary: 'Lists publishers with edition counts, and lets you rename, merge or delete them.', manualId: 'publishers' },
  { name: 'Genres', route: 'genres', summary: 'Shows the genre tree with work counts, and lets you add, rename, merge or delete genres.', manualId: 'genres' },
  { name: 'Wishlist', route: 'wishlist', summary: 'Finds books to add to your wishlist, shows series gaps, and keeps the list of books you want.', manualId: 'wishlist' },
  { name: 'On loan', route: 'loans', summary: 'Shows what you have lent out, grouped by borrower, and lets you lend a book or mark it returned.', manualId: 'on-loan' },
  { name: 'Bookshop', route: 'bookshop', summary: 'A phone-sized page for checking your library in a shop, even without a connection.', manualId: 'bookshop' },
  { name: 'AI Assistant', route: 'assistant', summary: 'Uses an AI provider to advise on books, clean up genres and suggest groupings and purchases.', manualId: 'ai-assistant' },
  { name: 'Tidy-up', route: 'tidy', summary: 'Lists the changes the AI has suggested to your library. Accept or reject each one, or accept every waiting suggestion shown. A suggestion about a book shows the book as it stands now, with buttons to accept or reject all the waiting suggestions of that book after a confirmation.', manualId: 'tidy-up' },
  { name: 'Duplicates', route: 'duplicates', summary: 'Finds pairs that may be the same author, work, book or edition. Merge or dismiss them, or for two books choose what happened: captured twice, two copies of one book, different editions, or not the same book.', manualId: 'duplicates' },
  { name: 'Collections', route: 'collection-recon', summary: 'Lists books that may be collections of several works, for you to check. Say whether each is a collection and whether its works are right, or add works to it.', manualId: 'collections' },
  { name: 'Privacy', route: 'privacy', summary: 'A placeholder page that holds no settings.', manualId: 'privacy' },
  { name: 'Manual', route: 'manual', summary: 'The full user guide, with a contents list.', manualId: 'navigation' },
];

export const helpConcepts: readonly HelpConcept[] = [
  { term: 'Book', meaning: 'The physical thing on your shelf: one volume, with your reading state, cover, tags and place in a series.' },
  { term: 'Work', meaning: 'A story, novel or play, apart from any volume it is printed in; most Books hold one, a compendium holds several.' },
  { term: 'Edition', meaning: 'One printing of a Book, with its ISBN, format, publisher and print date.' },
  { term: 'Copy', meaning: "One physical item of an Edition, with a condition, an acquired date and notes; one that leaves your collection is removed, not deleted, and can be restored. A short label such as signed, reading copy or Dad's tells two copies of the same book apart and shows beside the copy on the book page and on loans." },
  { term: 'Series and Collection', meaning: 'A Series is a numbered run with a known order; a Collection is a looser grouping with no fixed order.' },
  { term: 'Author and pen name', meaning: 'A pen name is its own Author row linked to the real author as an alias, so totals and searches roll up.' },
  { term: 'Genre', meaning: 'A label for a Work; genres have parents and children, so picking a child also picks its parent.' },
  { term: 'Tag', meaning: 'A free, flat label on a Book that you make up as you go.' },
  { term: 'Wishlist', meaning: 'Books you want but do not own, each with a title, author and priority.' },
  { term: 'Loan', meaning: 'A record that you lent a Copy to someone, with a borrower, a date lent and an optional due date.' },
];
