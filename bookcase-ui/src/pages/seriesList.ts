import type { components } from '../api/schema';

type SeriesListItem = components['schemas']['SeriesListItem'];

export interface Completion {
  text: string;
  color: 'success' | 'warning' | undefined;
}

// A Series with an expected count shows progress toward it; anything else just counts its books.
export function completion(item: SeriesListItem): Completion {
  const books = Number(item.bookCount);
  if (item.type === 'Series' && item.expectedCount != null) {
    const expected = Number(item.expectedCount);
    return { text: `${books} / ${expected}`, color: books >= expected ? 'success' : 'warning' };
  }
  return { text: `${books} books`, color: undefined };
}
