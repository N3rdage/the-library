import { describe, expect, it } from 'vitest';
import { emptyForm, normaliseIsbn, placeServerErrors, toRequest, validateForm, type AddBookForm } from './addBookRules';

function valid(changes: Partial<AddBookForm> = {}): AddBookForm {
  return { ...emptyForm(), title: 'Dune', author: 'Frank Herbert', ...changes };
}

describe('validateForm', () => {
  it('accepts a title and an author', () => {
    expect(validateForm(valid())).toEqual({});
  });

  it('requires a title and an author', () => {
    const errors = validateForm(emptyForm());

    expect(errors.title).toBeDefined();
    expect(errors.author).toBeDefined();
    expect(validateForm(valid({ title: '   ' })).title).toBeDefined();
  });

  it.each(['9780441172719', '0441172717', '978-0-441-17271-9', '044117271x'])('accepts the ISBN %s', (isbn) => {
    expect(validateForm(valid({ isbn })).isbn).toBeUndefined();
  });

  it.each(['12345', '97804411727', 'abcdefghij', '9780441172719 1'])('refuses the ISBN %s', (isbn) => {
    expect(validateForm(valid({ isbn })).isbn).toBeDefined();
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

  it('sends no ISBN when the field is blank', () => {
    expect(toRequest(valid({ isbn: ' ' })).edition?.isbn).toBeNull();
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

    expect(placed.fields).toEqual({ isbn: 'Bad ISBN.', datePrinted: 'Bad date.', author: 'No author.' });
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
    expect(placeServerErrors(undefined)).toEqual({ fields: {}, general: [] });
  });
});
