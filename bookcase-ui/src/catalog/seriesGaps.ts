import type { components } from '../api/schema';

type BookSnapshot = components['schemas']['BookSnapshot'];
type SeriesSnapshot = components['schemas']['SeriesSnapshot'];

export interface SeriesGap {
  seriesId: number;
  seriesName: string;
  seriesType: string;
  expectedCount: number;
  ownedCount: number;
  missingOrders: number[];
}

// The numbered slot a book fills, if any. An interquel such as 4.5 carries a
// display override and does not fill slot 4; a slot beyond the series' expected
// length is not counted either.
function slotOf(book: BookSnapshot, expectedCount: number): number | undefined {
  if (book.seriesOrderDisplay != null || book.seriesOrder == null) return undefined;
  const order = Number(book.seriesOrder);
  return Number.isInteger(order) && order > 0 && order <= expectedCount ? order : undefined;
}

// Series with a known length that are started but not complete, with the
// numbers still missing. Sorted by series name.
export function findSeriesGaps(series: SeriesSnapshot[], books: BookSnapshot[]): SeriesGap[] {
  const booksBySeries = new Map<number, BookSnapshot[]>();
  for (const book of books) {
    if (book.seriesId == null) continue;
    const id = Number(book.seriesId);
    booksBySeries.set(id, [...(booksBySeries.get(id) ?? []), book]);
  }

  const gaps: SeriesGap[] = [];
  for (const item of series) {
    const expectedCount = Number(item.expectedCount);
    const id = Number(item.id);
    const owned = booksBySeries.get(id);
    if (!(expectedCount > 0) || !owned) continue;

    const slots = new Set<number>();
    for (const book of owned) {
      const slot = slotOf(book, expectedCount);
      if (slot !== undefined) slots.add(slot);
    }
    const missingOrders: number[] = [];
    for (let order = 1; order <= expectedCount; order++) {
      if (!slots.has(order)) missingOrders.push(order);
    }
    if (!missingOrders.length) continue;

    gaps.push({ seriesId: id, seriesName: item.name, seriesType: item.type, expectedCount, ownedCount: slots.size, missingOrders });
  }
  return gaps.sort((left, right) => left.seriesName.localeCompare(right.seriesName, undefined, { sensitivity: 'base' }));
}
