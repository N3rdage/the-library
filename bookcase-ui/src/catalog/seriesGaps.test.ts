import { describe, expect, it } from 'vitest';
import type { components } from '../api/schema';
import { findSeriesGaps } from './seriesGaps';

type BookSnapshot = components['schemas']['BookSnapshot'];
type SeriesSnapshot = components['schemas']['SeriesSnapshot'];

function series(id: number | string, name: string, expectedCount: number | string | null): SeriesSnapshot {
  return { id, name, type: 'Series', expectedCount };
}

function inSeries(
  id: number,
  seriesId: number | string | null,
  seriesOrder: number | string | null,
  seriesOrderDisplay: string | null = null,
): BookSnapshot {
  return {
    id,
    title: `Book ${id}`,
    primaryAuthor: 'Someone',
    allAuthors: [],
    status: 'Unread',
    rating: 0,
    isbns: [],
    seriesId,
    seriesOrder,
    seriesOrderDisplay,
    coverUrl: null,
    editions: null,
    works: null,
  };
}

describe('findSeriesGaps', () => {
  it('lists the missing numbers of a started series', () => {
    const gaps = findSeriesGaps([series(1, 'Dune', 6)], [inSeries(1, 1, 1), inSeries(2, 1, 3)]);

    expect(gaps).toEqual([
      { seriesId: 1, seriesName: 'Dune', seriesType: 'Series', expectedCount: 6, ownedCount: 2, missingOrders: [2, 4, 5, 6] },
    ]);
  });

  it('skips a series with no expected count', () => {
    expect(findSeriesGaps([series(1, 'A', null), series(2, 'B', 0)], [inSeries(1, 1, 1), inSeries(2, 2, 1)])).toEqual([]);
  });

  it('skips a series with no books in it', () => {
    expect(findSeriesGaps([series(1, 'A', 3)], [inSeries(1, null, null)])).toEqual([]);
  });

  it('skips a complete series', () => {
    expect(findSeriesGaps([series(1, 'A', 2)], [inSeries(1, 1, 1), inSeries(2, 1, 2)])).toEqual([]);
  });

  it('does not let an interquel with a display fill its slot', () => {
    const gaps = findSeriesGaps([series(1, 'A', 4)], [inSeries(1, 1, 1), inSeries(2, 1, 4, '3.5')]);

    expect(gaps[0]?.missingOrders).toEqual([2, 3, 4]);
    expect(gaps[0]?.ownedCount).toBe(1);
  });

  it('ignores orders above the expected count', () => {
    const gaps = findSeriesGaps([series(1, 'A', 2)], [inSeries(1, 1, 1), inSeries(2, 1, 3)]);

    expect(gaps[0]?.missingOrders).toEqual([2]);
    expect(gaps[0]?.ownedCount).toBe(1);
  });

  it('does not let a missing, zero, negative or fractional order fill a slot', () => {
    const books = [inSeries(1, 1, null), inSeries(2, 1, 0), inSeries(3, 1, -1), inSeries(4, 1, 1.5), inSeries(5, 1, 2)];
    const gaps = findSeriesGaps([series(1, 'A', 3)], books);

    expect(gaps[0]?.missingOrders).toEqual([1, 3]);
    expect(gaps[0]?.ownedCount).toBe(1);
  });

  it('counts a duplicated number once', () => {
    const gaps = findSeriesGaps([series(1, 'A', 3)], [inSeries(1, 1, 2), inSeries(2, 1, 2)]);

    expect(gaps[0]?.ownedCount).toBe(1);
    expect(gaps[0]?.missingOrders).toEqual([1, 3]);
  });

  it('reads ids and numbers sent as strings', () => {
    const gaps = findSeriesGaps([series('1', 'A', '3')], [inSeries(1, '1', '2')]);

    expect(gaps[0]).toMatchObject({ seriesId: 1, expectedCount: 3, ownedCount: 1, missingOrders: [1, 3] });
  });

  it('sorts by series name, ignoring case', () => {
    const gaps = findSeriesGaps(
      [series(1, 'zeta', 2), series(2, 'Alpha', 2), series(3, 'beta', 2)],
      [inSeries(1, 1, 1), inSeries(2, 2, 1), inSeries(3, 3, 1)],
    );

    expect(gaps.map((gap) => gap.seriesName)).toEqual(['Alpha', 'beta', 'zeta']);
  });
});
