import { describe, expect, it } from 'vitest';
import { formatsText, illustratedByText, mergeRows, metaText, ownedText, paragraphs, yearSpan, type PageBook } from './seriesReading';

function book(id: number, order: number | null, title = `Book ${id}`): PageBook {
  return { id, title, subtitle: null, author: 'A. Writer', seriesOrder: order, seriesOrderDisplay: null, coverUrl: null, year: null, formats: [], illustrators: [] };
}

describe('mergeRows', () => {
  it('puts a gap row before the first higher-numbered book', () => {
    const rows = mergeRows([book(3, 3), book(1, 1), book(5, 5)], [2, 4]);
    expect(rows.map((r) => (r.kind === 'gap' ? `gap${r.order}` : `b${r.book.seriesOrder}`))).toEqual(['b1', 'gap2', 'b3', 'gap4', 'b5']);
  });

  it('keeps unnumbered books last and gaps ahead of them', () => {
    const rows = mergeRows([book(9, null), book(1, 1)], [2]);
    expect(rows.map((r) => r.kind)).toEqual(['book', 'gap', 'book']);
    expect(rows[2]).toMatchObject({ kind: 'book', book: { id: 9 } });
  });

  it('puts gaps past the last book at the end and handles no books', () => {
    expect(mergeRows([book(1, 1)], [2, 3]).map((r) => r.kind)).toEqual(['book', 'gap', 'gap']);
    expect(mergeRows([], [1])).toEqual([{ kind: 'gap', order: 1 }]);
  });
});

describe('header text', () => {
  it('words the owned count with and without an expected count', () => {
    expect(ownedText(3, 7)).toBe('3 owned of 7');
    expect(ownedText(3, null)).toBe('3 owned');
  });

  it('gives a span, one year, or nothing', () => {
    expect(yearSpan(1998, 2004)).toBe('1998–2004');
    expect(yearSpan(2001, 2001)).toBe('2001');
    expect(yearSpan(null, 2001)).toBe('2001');
    expect(yearSpan(null, null)).toBe('');
  });

  it('splits a description into paragraphs on blank lines', () => {
    expect(paragraphs('One.\n\nTwo\nstill two.\r\n\r\n  \n\nThree.')).toEqual(['One.', 'Two\nstill two.', 'Three.']);
    expect(paragraphs(null)).toEqual([]);
  });
});

describe('row text', () => {
  it('names formats in words', () => {
    expect(formatsText(['Hardcover', 'TradePaperback'])).toBe('Hardcover, Trade paperback');
  });

  it('joins the year and formats that are known', () => {
    expect(metaText({ ...book(1, 1), year: 1999, formats: ['LargePrint'] })).toBe('1999 · Large print');
    expect(metaText(book(1, 1))).toBe('');
  });

  it('names the illustrators, or nothing without any', () => {
    expect(illustratedByText(['A. Drawer', 'B. Inker'])).toBe('illustrated by A. Drawer, B. Inker');
    expect(illustratedByText([])).toBe('');
  });
});
