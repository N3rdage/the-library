import { describe, expect, it } from 'vitest';
import { emptyForm } from './addBookRules';
import { applyCandidate, fillBlanks, formFromCandidate, formFromLookup, type BookLookupResult, type BookSearchCandidate } from './lookupMapping';

const result = {
  isbn: '9780441172719',
  title: 'Dune',
  subtitle: null,
  author: 'Frank Herbert',
  publisher: 'Ace',
  genreCandidates: [],
  datePrinted: '1973-10-12',
  coverUrl: null,
  source: 'Open Library',
  datePrintedPrecision: 'Day',
} as BookLookupResult;

const candidate = {
  workKey: '/works/1',
  title: 'Dune',
  author: 'Frank Herbert',
  firstPublishYear: 1965,
  editionCount: 3,
  coverUrl: null,
  openLibraryUrl: null,
  publishers: ['Ace', 'Gollancz'],
  earliestEditionYear: 1973,
  latestEditionYear: 1973,
  isbn: '9780441172719',
  source: 'Open Library',
  isEdition: true,
} as BookSearchCandidate;

describe('formFromLookup', () => {
  it.each([
    ['Year', '1973'],
    ['Month', '1973-10'],
    ['Day', '1973-10-12'],
  ] as const)('writes the date printed at %s precision', (precision, expected) => {
    expect(formFromLookup({ ...result, datePrintedPrecision: precision }).datePrinted).toBe(expected);
  });

  it('maps the fields it was given and leaves out the rest', () => {
    expect(formFromLookup({ ...result, format: 'Hardcover' })).toEqual({
      title: 'Dune',
      author: 'Frank Herbert',
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1973-10-12',
      format: 'Hardcover',
    });
  });
});

describe('formFromCandidate', () => {
  it('fills the printing from an edition candidate', () => {
    expect(formFromCandidate(candidate)).toEqual({
      title: 'Dune',
      author: 'Frank Herbert',
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1973',
    });
  });

  it('leaves the year out when the editions span several', () => {
    expect(formFromCandidate({ ...candidate, latestEditionYear: 2019 }).datePrinted).toBeUndefined();
  });

  it('fills only the title and author from a work candidate', () => {
    expect(formFromCandidate({ ...candidate, isEdition: false })).toEqual({ title: 'Dune', author: 'Frank Herbert' });
  });
});

describe('applyCandidate', () => {
  it('replaces the search terms with the picked title and author, and fills only blank printing details', () => {
    const form = { ...emptyForm(), title: 'dune mess', author: 'herbert', publisher: 'Gollancz' };
    applyCandidate(form, { ...candidate, title: 'Dune Messiah' });

    expect(form).toMatchObject({
      title: 'Dune Messiah',
      author: 'Frank Herbert',
      publisher: 'Gollancz',
      isbn: '9780441172719',
      datePrinted: '1973',
    });
  });

  it('keeps a typed subtitle when the candidate has none', () => {
    const form = { ...emptyForm(), subtitle: 'A novel' };
    applyCandidate(form, { ...candidate, subtitle: null });

    expect(form.subtitle).toBe('A novel');
  });
});

describe('fillBlanks', () => {
  it('keeps what was typed and fills what is blank', () => {
    const form = { ...emptyForm(), title: 'My title' };
    fillBlanks(form, formFromLookup({ ...result, format: 'Hardcover' }));

    expect(form).toMatchObject({ title: 'My title', author: 'Frank Herbert', format: 'Hardcover' });
  });

  it('keeps a format that was chosen', () => {
    const form = { ...emptyForm(), format: 'LargePrint' as const };
    fillBlanks(form, { format: 'Hardcover' });

    expect(form.format).toBe('LargePrint');
  });
});
