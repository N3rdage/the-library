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
      authors: ['Frank Herbert'],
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
      authors: ['Frank Herbert'],
      firstPublished: '1965',
      isbn: '9780441172719',
      publisher: 'Ace',
      datePrinted: '1973',
    });
  });

  it('leaves the year out when the editions span several', () => {
    expect(formFromCandidate({ ...candidate, latestEditionYear: 2019 }).datePrinted).toBeUndefined();
  });

  it('fills only the work details and the cover from a work candidate', () => {
    const work = { ...candidate, isEdition: false, editionNumber: 2, normalizedFormat: 'Hardcover', coverUrl: 'https://c/x.jpg' } as BookSearchCandidate;

    expect(formFromCandidate(work)).toEqual({ title: 'Dune', authors: ['Frank Herbert'], firstPublished: '1965', coverUrl: 'https://c/x.jpg' });
  });

  it('fills the edition number and the normalised format from an edition candidate', () => {
    const found = formFromCandidate({ ...candidate, editionNumber: 2, normalizedFormat: 'MassMarketPaperback' });

    expect(found).toMatchObject({ editionNumber: '2', format: 'MassMarketPaperback' });
  });

  it('leaves the format out when the candidate has no normalised format', () => {
    expect(formFromCandidate(candidate)).not.toHaveProperty('format');
  });
});

describe('applyCandidate', () => {
  it('replaces the search terms with the picked title and author, and fills only blank printing details', () => {
    const form = { ...emptyForm(), title: 'dune mess', authors: ['herbert', 'Brian Herbert'], publisher: 'Gollancz' };
    applyCandidate(form, { ...candidate, title: 'Dune Messiah' });

    expect(form).toMatchObject({
      title: 'Dune Messiah',
      authors: ['Frank Herbert'],
      publisher: 'Gollancz',
      isbn: '9780441172719',
      datePrinted: '1973',
    });
  });

  it('fills a blank edition number and the default format from the candidate', () => {
    const form = emptyForm();
    applyCandidate(form, { ...candidate, editionNumber: 3, normalizedFormat: 'Hardcover' });

    expect(form).toMatchObject({ editionNumber: '3', format: 'Hardcover' });
  });

  it('keeps a typed edition number and a chosen format', () => {
    const form = { ...emptyForm(), editionNumber: '5', format: 'LargePrint' as const };
    applyCandidate(form, { ...candidate, editionNumber: 3, normalizedFormat: 'Hardcover' });

    expect(form).toMatchObject({ editionNumber: '5', format: 'LargePrint' });
  });

  it('keeps a typed subtitle when the candidate has none', () => {
    const form = { ...emptyForm(), subtitle: 'A novel' };
    applyCandidate(form, { ...candidate, subtitle: null });

    expect(form.subtitle).toBe('A novel');
  });
});

describe('cover, synopsis and first published', () => {
  const described = { ...result, coverUrl: 'https://c/dune.jpg', description: 'A desert planet.', descriptionSource: 'OpenLibrary' } as BookLookupResult;

  it('fills a blank cover and synopsis from a lookup and remembers where the synopsis came from', () => {
    const form = emptyForm();
    fillBlanks(form, formFromLookup(described));

    expect(form).toMatchObject({
      coverUrl: 'https://c/dune.jpg',
      synopsis: 'A desert planet.',
      foundSynopsis: 'A desert planet.',
      foundSynopsisSource: 'OpenLibrary',
    });
  });

  it('keeps a typed cover and synopsis, and the source that goes with the typed one', () => {
    const form = { ...emptyForm(), coverUrl: 'https://mine/c.jpg', synopsis: 'Mine.', foundSynopsisSource: 'Trove' as const };
    fillBlanks(form, formFromLookup(described));

    expect(form).toMatchObject({ coverUrl: 'https://mine/c.jpg', synopsis: 'Mine.', foundSynopsis: '', foundSynopsisSource: 'Trove' });
  });

  it('gives a synopsis with no source the source None', () => {
    expect(formFromLookup({ ...described, descriptionSource: undefined }).foundSynopsisSource).toBe('None');
  });

  it('fills a blank first-published year from a picked candidate and keeps a typed one', () => {
    const blank = emptyForm();
    applyCandidate(blank, candidate);
    const typed = { ...emptyForm(), firstPublished: '1966' };
    applyCandidate(typed, candidate);

    expect(blank.firstPublished).toBe('1965');
    expect(typed.firstPublished).toBe('1966');
  });

  it('fills the cover of a picked candidate when blank', () => {
    const form = emptyForm();
    applyCandidate(form, { ...candidate, coverUrl: 'https://c/x.jpg' });

    expect(form.coverUrl).toBe('https://c/x.jpg');
  });

  it('leaves the synopsis and first-published date of a collection alone but fills its cover', () => {
    const form = { ...emptyForm(), isCollection: true };
    fillBlanks(form, { ...formFromLookup(described), firstPublished: '1965' });

    expect(form).toMatchObject({ coverUrl: 'https://c/dune.jpg', synopsis: '', foundSynopsis: '', foundSynopsisSource: 'None', firstPublished: '' });
  });
});

describe('fillBlanks', () => {
  it('keeps what was typed and fills what is blank', () => {
    const form = { ...emptyForm(), title: 'My title' };
    fillBlanks(form, formFromLookup({ ...result, format: 'Hardcover' }));

    expect(form).toMatchObject({ title: 'My title', authors: ['Frank Herbert'], format: 'Hardcover' });
  });

  it('seeds the authors only when the list is empty', () => {
    const typed = { ...emptyForm(), authors: ['Brian Herbert', 'Kevin J. Anderson'] };
    fillBlanks(typed, formFromLookup(result));
    const blank = emptyForm();
    fillBlanks(blank, formFromLookup(result));

    expect(typed.authors).toEqual(['Brian Herbert', 'Kevin J. Anderson']);
    expect(blank.authors).toEqual(['Frank Herbert']);
  });

  it('keeps the contributors a form already holds', () => {
    const contributors = [{ name: 'Ed Itor', role: 'Editor' as const }];
    const form = { ...emptyForm(), contributors };
    fillBlanks(form, { contributors: [{ name: 'Other', role: 'Translator' }] });

    expect(form.contributors).toEqual(contributors);
  });

  it('keeps a format that was chosen', () => {
    const form = { ...emptyForm(), format: 'LargePrint' as const };
    fillBlanks(form, { format: 'Hardcover' });

    expect(form.format).toBe('LargePrint');
  });
});
