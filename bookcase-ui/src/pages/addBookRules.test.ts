import { describe, expect, it } from 'vitest';
import {
  attachWork,
  categoryItems,
  conditionItems,
  detachWork,
  emptyForm,
  emptyRow,
  formatItems,
  normaliseIsbn,
  placeholderOrder,
  placeServerErrors,
  setSingleAuthor,
  setSingleGenre,
  toFillRequest,
  toRequest,
  validateForm,
  type AddBookForm,
} from './addBookRules';

function valid(changes: Partial<AddBookForm> = {}): AddBookForm {
  return { ...emptyForm(), title: 'Dune', authors: ['Frank Herbert'], ...changes };
}

describe('validateForm', () => {
  it('accepts a title and an author', () => {
    expect(validateForm(valid())).toEqual({});
  });

  it('accepts a book credited only to an editor', () => {
    const form = valid({ authors: [], contributors: [{ name: 'Ada Editor', role: 'Editor' }] });

    expect(validateForm(form).authors).toBeUndefined();
  });

  it('refuses a book with nobody credited, and says so', () => {
    expect(validateForm(valid({ authors: [] })).authors).toBe('Enter an author or another contributor.');
  });

  it('does not count a contributor with a blank name', () => {
    const form = valid({ authors: [], contributors: [{ name: '   ', role: 'Editor' }] });

    expect(validateForm(form).authors).toBe('Enter an author or another contributor.');
  });

  it('requires a title and an author', () => {
    const errors = validateForm(emptyForm());

    expect(errors.title).toBeDefined();
    expect(errors.authors).toBeDefined();
    expect(validateForm(valid({ authors: [' '] })).authors).toBeDefined();
    expect(validateForm(valid({ title: '   ' })).title).toBeDefined();
  });

  it.each(['9780441172719', '0441172717', '978-0-441-17271-9', '044117271x'])('accepts the ISBN %s', (isbn) => {
    expect(validateForm(valid({ isbn })).isbn).toBeUndefined();
  });

  it.each(['12345', '97804411727', 'abcdefghij', '9780441172719 1'])('refuses the ISBN %s', (isbn) => {
    expect(validateForm(valid({ isbn })).isbn).toBeDefined();
  });

  it.each(['', '1', '99'])('accepts the edition number "%s"', (editionNumber) => {
    expect(validateForm(valid({ editionNumber })).editionNumber).toBeUndefined();
  });

  it.each(['0', '100', '2.5', '-1', 'two'])('refuses the edition number "%s"', (editionNumber) => {
    expect(validateForm(valid({ editionNumber })).editionNumber).toBeDefined();
  });

  it('places a server edition number error on its field', () => {
    expect(placeServerErrors({ 'edition.editionNumber': ['Bad.'] }).fields).toEqual({ editionNumber: 'Bad.' });
  });

  it('keeps the rating between 0 and 5', () => {
    expect(validateForm(valid({ rating: 0 })).rating).toBeUndefined();
    expect(validateForm(valid({ rating: 5 })).rating).toBeUndefined();
    expect(validateForm(valid({ rating: 6 })).rating).toBeDefined();
    expect(validateForm(valid({ rating: -1 })).rating).toBeDefined();
    expect(validateForm(valid({ rating: 2.5 })).rating).toBeDefined();
  });

  it('limits the text lengths the Add page limits', () => {
    const errors = validateForm(
      valid({ title: 'x'.repeat(301), subtitle: 'x'.repeat(301), publisher: 'x'.repeat(201), notes: 'x'.repeat(501) }),
    );

    expect(Object.keys(errors).sort()).toEqual(['notes', 'publisher', 'subtitle', 'title']);
  });

  it('limits the synopsis to 4000 characters', () => {
    expect(validateForm(valid({ synopsis: 'x'.repeat(4000) })).synopsis).toBeUndefined();
    expect(validateForm(valid({ synopsis: 'x'.repeat(4001) })).synopsis).toBe('The synopsis can be at most 4000 characters.');
  });

  it('places the server errors for the cover, the synopsis and the first-published date on their fields', () => {
    const placed = placeServerErrors({ DefaultCoverArtUrl: ['Bad cover.'], 'Work.Synopsis': ['Too long.'], 'work.firstPublished': ['Bad date.'] });

    expect(placed.fields).toEqual({ coverUrl: 'Bad cover.', synopsis: 'Too long.', firstPublished: 'Bad date.' });
    expect(placed.general).toEqual([]);
  });
});

describe('toRequest', () => {
  it('maps the form to a single-work CreateBookRequest with synopsisSource None', () => {
    const request = toRequest(
      valid({ subtitle: ' Book one ', isbn: '978-0-441-17271-9', publisher: 'Ace', datePrinted: '1990', notes: '', rating: 4 }),
    );

    expect(request.title).toBe('Dune');
    expect(request.rating).toBe(4);
    expect(request.notes).toBeNull();
    expect(request.collection).toBeNull();
    expect(request.copyCondition).toBe('Good');
    expect(request.work).toMatchObject({ subtitle: 'Book one', authors: ['Frank Herbert'], synopsis: null, synopsisSource: 'None' });
    expect(request.edition).toMatchObject({ isbn: '9780441172719', format: 'TradePaperback', publisher: 'Ace', datePrinted: '1990' });
  });

  it('sends every author once and the contributors the form holds', () => {
    const contributors = [{ name: 'Ed Itor', role: 'Editor' as const }];
    const request = toRequest(valid({ authors: [' Frank Herbert ', 'frank herbert', 'Brian Herbert'], contributors }));

    expect(request.work).toMatchObject({ authors: ['Frank Herbert', 'Brian Herbert'], contributors });
    expect(toRequest(valid()).work).toMatchObject({ contributors: null });
  });

  it('sends the cover, the first-published date and the synopsis the form holds', () => {
    const request = toRequest(valid({ coverUrl: ' https://covers.example/dune.jpg ', firstPublished: ' 1965 ', synopsis: ' A desert planet. ' }));

    expect(request.defaultCoverArtUrl).toBe('https://covers.example/dune.jpg');
    expect(request.work).toMatchObject({ firstPublished: '1965', synopsis: 'A desert planet.' });
    expect(request.edition?.coverUrl).toBeNull();
  });

  it('sends none of them when they are blank', () => {
    const request = toRequest(valid({ coverUrl: ' ', firstPublished: ' ', synopsis: ' ' }));

    expect(request.defaultCoverArtUrl).toBeNull();
    expect(request.work).toMatchObject({ firstPublished: null, synopsis: null, synopsisSource: 'None' });
  });

  it('keeps the found source for a synopsis left as found, line breaks aside', () => {
    const found = { foundSynopsis: 'A desert planet.\nSpice.', foundSynopsisSource: 'OpenLibrary' as const };

    expect(toRequest(valid({ ...found, synopsis: ' A desert planet.\r\nSpice. ' })).work?.synopsisSource).toBe('OpenLibrary');
  });

  it('calls an edited synopsis Manual, and one with no found source too', () => {
    const found = { foundSynopsis: 'A desert planet.', foundSynopsisSource: 'GoogleBooks' as const };

    expect(toRequest(valid({ ...found, synopsis: 'A desert world.' })).work?.synopsisSource).toBe('Manual');
    expect(toRequest(valid({ synopsis: 'Typed by hand.' })).work?.synopsisSource).toBe('Manual');
  });

  it('sends no series and no genres when none are chosen', () => {
    const request = toRequest(valid({ seriesOrder: '3' }));

    expect(request.series).toBeNull();
    expect(request.work?.genreIds).toBeNull();
  });

  it('sends an existing series by id with its order label, and the genre ids', () => {
    const request = toRequest(valid({ seriesId: 4, seriesName: 'Foundation', seriesOrder: ' 3.5 ', genreIds: [1, 2] }));

    expect(request.series).toEqual({ seriesId: 4, name: null, orderLabel: '3.5' });
    expect(request.work?.genreIds).toEqual([1, 2]);
  });

  it('sends a new series by name, with no order label when blank', () => {
    expect(toRequest(valid({ seriesName: ' Hyperion ', seriesOrder: ' ' })).series).toEqual({
      seriesId: null,
      name: 'Hyperion',
      orderLabel: null,
    });
  });

  it('sends the edition number, and null when it is blank', () => {
    expect(toRequest(valid({ editionNumber: ' 3 ' })).edition?.editionNumber).toBe(3);
    expect(toRequest(valid({ editionNumber: '' })).edition?.editionNumber).toBeNull();
  });

  it('sends no ISBN when the field is blank', () => {
    expect(toRequest(valid({ isbn: ' ' })).edition?.isbn).toBeNull();
  });
});

describe('formatItems', () => {
  it('spaces the format names out and keeps the enum value', () => {
    expect(formatItems.map((f) => f.title)).toEqual(['Hardcover', 'Trade Paperback', 'Mass Market Paperback', 'Large Print']);
    expect(formatItems[1]!.value).toBe('TradePaperback');
  });
});

describe('categoryItems and conditionItems', () => {
  it('name the values as Bookcase shows them and keep the enum value', () => {
    expect(categoryItems.map((c) => c.title)).toEqual(['Fiction', 'Non-Fiction']);
    expect(categoryItems[1]!.value).toBe('NonFiction');
    expect(conditionItems.map((c) => c.title)).toEqual(['As New', 'Fine', 'Very Good', 'Good', 'Fair', 'Poor']);
    expect(conditionItems[0]!.value).toBe('AsNew');
  });
});

describe('normaliseIsbn', () => {
  it('drops hyphens and spaces', () => {
    expect(normaliseIsbn('978 0-441 17271-9')).toBe('9780441172719');
  });
});

describe('placeServerErrors', () => {
  it('puts errors on their fields whatever the key case and the rest in general', () => {
    const placed = placeServerErrors({
      'edition.isbn': ['Bad ISBN.'],
      'Edition.DatePrinted': ['Bad date.'],
      'work.authors': ['No author.'],
      body: ['Odd.'],
    });

    expect(placed.fields).toEqual({ isbn: 'Bad ISBN.', datePrinted: 'Bad date.', authors: 'No author.' });
    expect(placed.general).toEqual(['Odd.']);
  });

  it('puts series and genre errors on their pickers, a genre index included', () => {
    const placed = placeServerErrors({
      series: ['Bad series.'],
      'series.orderLabel': ['Bad order.'],
      'work.genreIds[1]': ['Bad genre.'],
    });

    expect(placed.fields).toEqual({ seriesName: 'Bad series.', seriesOrder: 'Bad order.', genreIds: 'Bad genre.' });
    expect(placed.general).toEqual([]);
  });

  it('copes with no errors map', () => {
    expect(placeServerErrors(undefined)).toEqual({ fields: {}, rows: {}, general: [] });
  });

  it('puts a collection row error on that row and field, whatever the key case', () => {
    const [first, second] = [emptyRow(), emptyRow()];
    const placed = placeServerErrors(
      {
        'collection.rows[1].firstPublished': ['Bad date.'],
        'Collection.Rows[0].Title': ['No title.'],
        'collection.rows[0].genreIds[2]': ['Bad genre.'],
        collection: ['Odd.'],
      },
      [first, second],
    );

    expect(placed.rows).toEqual({
      [first.id]: { title: 'No title.', genreIds: 'Bad genre.' },
      [second.id]: { firstPublished: 'Bad date.' },
    });
    expect(placed.fields).toEqual({});
    expect(placed.general).toEqual(['Odd.']);
  });
});

describe('collections', () => {
  function collection(changes: Partial<AddBookForm> = {}): AddBookForm {
    return { ...emptyForm(), title: 'Selected Stories', isCollection: true, ...changes };
  }

  it('starts with one empty row', () => {
    expect(emptyForm().rows).toEqual([{ ...emptyRow(), id: expect.any(String) }]);
  });

  it('asks for a title but no author', () => {
    expect(validateForm(collection())).toEqual({});
    expect(validateForm(collection({ title: '' })).title).toBeDefined();
  });

  it('sends the rows and no single work', () => {
    const request = toRequest(
      collection({
        rows: [
          { ...emptyRow(), title: ' Dune ', subtitle: ' One ', firstPublished: '1965', authors: [' Frank Herbert ', 'frank herbert'], genreIds: [2] },
          { ...emptyRow(), title: 'Emma' },
        ],
      }),
    );

    expect(request.work).toBeNull();
    expect(request.collection).toEqual({
      rows: [
        {
          attachedWorkId: null,
          title: 'Dune',
          subtitle: 'One',
          firstPublished: '1965',
          authors: ['Frank Herbert'],
          contributors: null,
          genreIds: [2],
        },
        { attachedWorkId: null, title: 'Emma', subtitle: null, firstPublished: null, authors: null, contributors: null, genreIds: null },
      ],
      singleAuthor: false,
      singleGenre: false,
      sharedAuthors: null,
      sharedGenreIds: null,
    });
  });

  it('sends an attached work by its id alone', () => {
    const row = { ...emptyRow(), title: 'Dune', authors: ['Frank Herbert'], genreIds: [2] };
    attachWork(row, { id: 9, title: 'Dune', subtitle: null, authorName: 'Frank Herbert', firstPublishedYear: 1965, bookCount: 2 });

    expect(row).toMatchObject({ attachedWorkId: 9, attachedAuthor: 'Frank Herbert' });
    expect(toRequest(collection({ rows: [row] })).collection?.rows).toEqual([
      { attachedWorkId: 9, title: null, subtitle: null, firstPublished: null, authors: null, contributors: null, genreIds: null },
    ]);

    detachWork(row);

    expect(row).toMatchObject({ attachedWorkId: null, attachedAuthor: '', title: 'Dune', authors: ['Frank Herbert'] });
  });

  it('sends the shared authors and genres and leaves them off the rows', () => {
    const request = toRequest(
      collection({
        singleAuthor: true,
        singleGenre: true,
        sharedAuthors: ['Agatha Christie'],
        sharedGenreIds: [3],
        rows: [{ ...emptyRow(), title: 'Poirot', authors: ['Someone Else'], genreIds: [9] }],
      }),
    );

    expect(request.collection).toMatchObject({
      singleAuthor: true,
      singleGenre: true,
      sharedAuthors: ['Agatha Christie'],
      sharedGenreIds: [3],
      rows: [{ title: 'Poirot', authors: null, genreIds: null }],
    });
  });

  it('starts a shared list from the rows and hands it back to them when switched off', () => {
    const form = collection({
      rows: [
        { ...emptyRow(), authors: ['Ann', 'Bo'], genreIds: [1] },
        { ...emptyRow(), authors: ['ann', 'Cy'], genreIds: [1, 2] },
      ],
    });

    setSingleAuthor(form, true);
    setSingleGenre(form, true);

    expect(form).toMatchObject({ singleAuthor: true, singleGenre: true, sharedAuthors: ['Ann', 'Bo', 'Cy'], sharedGenreIds: [1, 2] });

    form.sharedAuthors = ['Dee'];
    setSingleAuthor(form, false);
    setSingleGenre(form, false);

    expect(form.rows.map((row) => row.authors)).toEqual([['Dee'], ['Dee']]);
    expect(form.rows.map((row) => row.genreIds)).toEqual([[1, 2], [1, 2]]);
    expect(form.rows[0]!.authors).not.toBe(form.rows[1]!.authors);
  });
});

describe('placeholderOrder', () => {
  it('is the whole-number order of a chosen series', () => {
    expect(placeholderOrder(valid({ seriesId: 4, seriesOrder: ' 12 ' }))).toBe(12);
  });

  it.each([
    { seriesId: null, seriesOrder: '12' },
    { seriesId: 4, seriesOrder: '4.5' },
    { seriesId: 4, seriesOrder: '0' },
    { seriesId: 4, seriesOrder: '' },
    { seriesId: 4, seriesOrder: '12', isCollection: true },
    { seriesId: 4, seriesOrder: '12', noIsbn: true },
  ])('is none for %o', (changes) => {
    expect(placeholderOrder(valid(changes))).toBeNull();
  });
});

describe('toFillRequest', () => {
  it('takes the title, credits and edition details from the form', () => {
    const form = valid({
      subtitle: 'A tale',
      contributors: [{ name: 'Ed Itor', role: 'Editor' }],
      isbn: '978-0-441-17271-9',
      format: 'Hardcover',
      datePrinted: '1999-05',
      publisher: ' Ace ',
      coverUrl: 'https://example.com/c.jpg',
      workTitle: 'Dune (novel)',
      editionCoverUrl: 'https://example.com/e.jpg',
    });

    expect(toFillRequest(form)).toEqual({
      title: 'Dune',
      workTitle: 'Dune (novel)',
      subtitle: 'A tale',
      authors: ['Frank Herbert'],
      contributors: [{ name: 'Ed Itor', role: 'Editor' }],
      isbn: '9780441172719',
      format: 'Hardcover',
      datePrinted: '1999-05',
      publisher: 'Ace',
      coverUrl: 'https://example.com/c.jpg',
      editionCoverUrl: 'https://example.com/e.jpg',
    });
  });
});
