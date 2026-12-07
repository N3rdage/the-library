import { describe, expect, it } from 'vitest';
import type { BookSnapshot } from './catalogStore';
import { authorLine, editionLine, isLookupIsbn, normaliseIsbnInput, seriesLine } from './isbnLookup';

function book(overrides: Partial<BookSnapshot> = {}): BookSnapshot {
  return {
    id: 1,
    title: 'Dune',
    primaryAuthor: 'Frank Herbert',
    allAuthors: [{ name: 'Frank Herbert', role: 'Author' }],
    status: 'Read',
    rating: 0,
    isbns: [],
    seriesId: null,
    seriesOrder: null,
    ...overrides,
  };
}

describe('normaliseIsbnInput', () => {
  it('strips hyphens and spaces', () => {
    expect(normaliseIsbnInput(' 978-0-553-28789-9 ')).toBe('9780553287899');
  });

  it('upper-cases a trailing x', () => {
    expect(normaliseIsbnInput('0 8044 2957 x')).toBe('080442957X');
  });

  it('drops any other character', () => {
    expect(normaliseIsbnInput('ISBN: 9780441172719.')).toBe('9780441172719');
  });
});

describe('isLookupIsbn', () => {
  it('accepts 10 to 13 characters only', () => {
    expect(isLookupIsbn('080442957X')).toBe(true);
    expect(isLookupIsbn('9780441172719')).toBe(true);
    expect(isLookupIsbn('123456789')).toBe(false);
    expect(isLookupIsbn('12345678901234')).toBe(false);
  });
});

describe('authorLine', () => {
  it('uses the primary author for one author', () => {
    expect(authorLine(book())).toBe('Frank Herbert');
  });

  it('lists several authors and leaves out other roles', () => {
    const line = authorLine(
      book({
        allAuthors: [
          { name: 'Terry Pratchett', role: 'Author' },
          { name: 'Neil Gaiman', role: 'author' },
          { name: 'Paul Kidby', role: 'Illustrator' },
        ],
      }),
    );

    expect(line).toBe('Terry Pratchett, Neil Gaiman');
  });
});

describe('seriesLine', () => {
  it('has nothing without a series', () => {
    expect(seriesLine(book(), undefined)).toBeUndefined();
  });

  it('gives the series and the position', () => {
    expect(seriesLine(book({ seriesOrder: 2 }), 'Dune')).toBe('Dune, book 2');
    expect(seriesLine(book({ seriesOrder: 2, seriesOrderDisplay: '2.5' }), 'Dune')).toBe('Dune, book 2.5');
  });

  it('gives only the series when the book has no position', () => {
    expect(seriesLine(book(), 'Dune')).toBe('Dune');
  });
});

describe('editionLine', () => {
  it('adds the edition number when there is one', () => {
    expect(editionLine({ format: 'Paperback', editionNumber: 3 })).toBe('Paperback, edition 3');
    expect(editionLine({ format: 'Hardcover', editionNumber: null })).toBe('Hardcover');
  });

  it('names the format as Bookcase shows it', () => {
    expect(editionLine({ format: 'MassMarketPaperback', editionNumber: null })).toBe('Mass Market Paperback');
    expect(editionLine({ format: 'TradePaperback', editionNumber: 2 })).toBe('Trade Paperback, edition 2');
  });
});
