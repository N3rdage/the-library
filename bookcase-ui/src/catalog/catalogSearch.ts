import type { components } from '../api/schema';

type BookSnapshot = components['schemas']['BookSnapshot'];
type AuthorSnapshot = components['schemas']['AuthorSnapshot'];

export const defaultSearchLimit = 20;

function byText(left: string, right: string): number {
  return left.localeCompare(right, undefined, { sensitivity: 'base' });
}

// Authors whose name contains the query, whether canonical or a pen-name alias.
// Each hit is resolved to its canonical author, so searching an alias finds the
// real author; an alias whose canonical row is missing is skipped, as the
// Blazor bookshop does. Duplicates collapse, and the result is sorted by name.
export function matchAuthors(authors: AuthorSnapshot[], query: string, limit = defaultSearchLimit): AuthorSnapshot[] {
  const needle = query.trim().toLowerCase();
  if (!needle) return [];
  const canonicalById = new Map(authors.map((author) => [Number(author.id), author]));
  const found = new Map<number, AuthorSnapshot>();
  for (const author of authors) {
    if (!author.name.toLowerCase().includes(needle)) continue;
    const canonical = canonicalById.get(Number(author.canonicalId));
    if (canonical) found.set(Number(canonical.id), canonical);
  }
  return [...found.values()].sort((left, right) => byText(left.name, right.name)).slice(0, limit);
}

// Books crediting the canonical author or any of that author's aliases, in any role.
export function booksByAuthor(authors: AuthorSnapshot[], books: BookSnapshot[], canonicalId: number): BookSnapshot[] {
  const names = new Set(authors.filter((author) => Number(author.canonicalId) === canonicalId).map((author) => author.name));
  return books
    .filter((book) => book.allAuthors.some((credit) => names.has(credit.name)))
    .sort((left, right) => byText(left.title, right.title));
}

export function matchTitles(books: BookSnapshot[], query: string, limit = defaultSearchLimit): BookSnapshot[] {
  const needle = query.trim().toLowerCase();
  if (!needle) return [];
  return books
    .filter((book) => book.title.toLowerCase().includes(needle))
    .sort((left, right) => byText(left.title, right.title))
    .slice(0, limit);
}
