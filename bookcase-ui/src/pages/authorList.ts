import type { components } from '../api/schema';

export type AuthorRow = components['schemas']['AuthorRow'];

export interface AuthorFilter {
  search: string;
  showAliases: boolean;
  unusedOnly: boolean;
}

// Ports AuthorListViewModel.FilteredAuthors: the search matches the row's name or any of its
// alias names (so "Bachman" surfaces King), ignoring case.
export function filterAuthors(authors: readonly AuthorRow[], filter: AuthorFilter): AuthorRow[] {
  const term = filter.search.trim().toLowerCase();
  return authors.filter((a) => {
    if (filter.unusedOnly && !a.isUnused) return false;
    if (!filter.showAliases && a.canonicalAuthorId != null) return false;
    if (!term) return true;
    return a.name.toLowerCase().includes(term) || a.aliasNames.some((n) => n.toLowerCase().includes(term));
  });
}

export const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`;

export function deletedMessage(count: number): string {
  return `Deleted ${plural(count, 'unused author')}.`;
}
