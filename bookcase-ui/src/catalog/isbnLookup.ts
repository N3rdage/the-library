import type { BookSnapshot } from './catalogStore';

// The saved catalogue holds ISBNs as bare digits, so what was typed or pasted
// ("978-0-553-28789-9", "0 8044 2957 x") is reduced to digits and a capital X.
// There is no ISBN-10 to ISBN-13 conversion: the catalogue matches ISBNs as
// stored, as the Blazor bookshop does.
export function normaliseIsbnInput(raw: string): string {
  return raw.replace(/[^0-9Xx]/g, '').toUpperCase();
}

export function isLookupIsbn(isbn: string): boolean {
  return isbn.length >= 10 && isbn.length <= 13;
}

// The credited authors when there are several, else the primary author.
export function authorLine(book: BookSnapshot): string {
  const names = book.allAuthors.filter((entry) => entry.role.toLowerCase() === 'author').map((entry) => entry.name);
  return names.length > 1 ? names.join(', ') : book.primaryAuthor;
}

export function seriesLine(book: BookSnapshot, seriesName: string | undefined): string | undefined {
  if (!seriesName) return undefined;
  const position = book.seriesOrderDisplay ?? (book.seriesOrder == null ? undefined : String(book.seriesOrder));
  return position ? `${seriesName}, book ${position}` : seriesName;
}

export function editionLine(edition: { format: string; editionNumber?: number | string | null }): string {
  return edition.editionNumber == null ? edition.format : `${edition.format}, edition ${edition.editionNumber}`;
}
