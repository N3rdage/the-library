import { describe, expect, it } from 'vitest';
import { orderLabel, sortBooks, toSeriesBook, type SeriesBook } from './seriesBooks';

const book = (id: number, title: string, seriesOrder: number | null, seriesOrderDisplay: string | null = null): SeriesBook => ({
  id,
  title,
  author: 'A',
  seriesOrder,
  seriesOrderDisplay,
});

describe('seriesBooks', () => {
  it('sorts by order with unordered books last, then by title', () => {
    const sorted = sortBooks([book(1, 'Zed', null), book(2, 'Beta', 2), book(3, 'Alpha', null), book(4, 'Gamma', 2), book(5, 'One', 1)]);
    expect(sorted.map((b) => b.title)).toEqual(['One', 'Beta', 'Gamma', 'Alpha', 'Zed']);
  });

  it('does not change the input array', () => {
    const input = [book(1, 'B', 2), book(2, 'A', 1)];
    sortBooks(input);
    expect(input.map((b) => b.id)).toEqual([1, 2]);
  });

  it('labels with the display override, else the number, else blank', () => {
    expect(orderLabel(book(1, 'a', 4, '4.5'))).toBe('4.5');
    expect(orderLabel(book(1, 'a', 4))).toBe('4');
    expect(orderLabel(book(1, 'a', null, 'II'))).toBe('II');
    expect(orderLabel(book(1, 'a', null))).toBe('');
  });

  it('converts string ids and orders to numbers', () => {
    expect(toSeriesBook({ id: '3', title: 't', author: 'a', seriesOrder: '2', seriesOrderDisplay: null })).toEqual({
      id: 3,
      title: 't',
      author: 'a',
      seriesOrder: 2,
      seriesOrderDisplay: null,
    });
  });
});
