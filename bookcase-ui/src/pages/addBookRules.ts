import type { components } from '../api/schema';

type Schemas = components['schemas'];

export type BookFormat = Schemas['BookFormat'];
export type BookStatus = Schemas['BookStatus'];
export type BookCategory = Schemas['BookCategory'];
export type BookCondition = Schemas['BookCondition'];
export type CreateBookRequest = Schemas['CreateBookRequest'];

export interface AddBookForm {
  title: string;
  subtitle: string;
  author: string;
  isbn: string;
  format: BookFormat;
  publisher: string;
  datePrinted: string;
  category: BookCategory;
  status: BookStatus;
  rating: number;
  notes: string;
  copyCondition: BookCondition;
  seriesId: number | null;
  seriesName: string;
  seriesOrder: string;
  genreIds: number[];
}

export type FormField = keyof AddBookForm;
export type FieldErrors = Partial<Record<FormField, string>>;

export const formats: BookFormat[] = ['Hardcover', 'TradePaperback', 'MassMarketPaperback', 'LargePrint'];
export const statuses: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];
export const categories: BookCategory[] = ['Fiction', 'NonFiction'];
export const conditions: BookCondition[] = ['AsNew', 'Fine', 'VeryGood', 'Good', 'Fair', 'Poor'];
export const ratings = [0, 1, 2, 3, 4, 5];

export function emptyForm(): AddBookForm {
  return {
    title: '',
    subtitle: '',
    author: '',
    isbn: '',
    format: 'TradePaperback',
    publisher: '',
    datePrinted: '',
    category: 'Fiction',
    status: 'Unread',
    rating: 0,
    notes: '',
    copyCondition: 'Good',
    seriesId: null,
    seriesName: '',
    seriesOrder: '',
    genreIds: [],
  };
}

// The Blazor Add page's limits (BookFormViewModel, WorkFormViewModel and
// EditionFormViewModel): a 10- or 13-digit ISBN, text lengths, rating 0 to 5.
const isbnShape = /^(97(8|9))?\d{9}(\d|X|x)$/;
const titleMax = 300;
const publisherMax = 200;
const notesMax = 500;

// Hyphens and spaces are how an ISBN is printed; the server gets the bare digits.
export function normaliseIsbn(isbn: string): string {
  return isbn.replace(/[\s-]/g, '');
}

export function looksLikeIsbn(text: string): boolean {
  return isbnShape.test(normaliseIsbn(text));
}

export function validateForm(form: AddBookForm): FieldErrors {
  const errors: FieldErrors = {};
  if (form.title.trim() === '') errors.title = 'Enter a title.';
  else if (form.title.length > titleMax) errors.title = `The title can be at most ${titleMax} characters.`;
  if (form.subtitle.length > titleMax) errors.subtitle = `The subtitle can be at most ${titleMax} characters.`;
  if (form.author.trim() === '') errors.author = 'Enter an author.';
  if (form.isbn.trim() !== '' && !isbnShape.test(normaliseIsbn(form.isbn))) {
    errors.isbn = 'Enter a valid 10- or 13-digit ISBN.';
  }
  if (form.publisher.length > publisherMax) errors.publisher = `The publisher can be at most ${publisherMax} characters.`;
  if (form.notes.length > notesMax) errors.notes = `The notes can be at most ${notesMax} characters.`;
  if (!Number.isInteger(form.rating) || form.rating < 0 || form.rating > 5) {
    errors.rating = 'The rating is from 0 to 5.';
  }
  return errors;
}

function textOrNull(text: string): string | null {
  const trimmed = text.trim();
  return trimmed === '' ? null : trimmed;
}

// A chosen existing series travels by id alone; a new one by its name, which
// the server finds or creates. No series at all is null.
function seriesRequest(form: AddBookForm): CreateBookRequest['series'] {
  const name = form.seriesName.trim();
  if (name === '') return null;
  return { seriesId: form.seriesId, name: form.seriesId === null ? name : null, orderLabel: textOrNull(form.seriesOrder) };
}

export function toRequest(form: AddBookForm): CreateBookRequest {
  return {
    title: form.title.trim(),
    category: form.category,
    status: form.status,
    rating: form.rating,
    notes: textOrNull(form.notes),
    defaultCoverArtUrl: null,
    work: {
      title: null,
      subtitle: textOrNull(form.subtitle),
      firstPublished: null,
      authors: [form.author.trim()],
      contributors: null,
      genreIds: form.genreIds.length > 0 ? [...form.genreIds] : null,
      synopsis: null,
      synopsisSource: 'None',
    },
    collection: null,
    edition: {
      isbn: textOrNull(normaliseIsbn(form.isbn)),
      format: form.format,
      editionNumber: null,
      datePrinted: textOrNull(form.datePrinted),
      publisher: textOrNull(form.publisher),
      coverUrl: null,
    },
    copyCondition: form.copyCondition,
    series: seriesRequest(form),
  };
}

const serverFields: Record<string, FormField> = {
  title: 'title',
  'work.title': 'title',
  'work.subtitle': 'subtitle',
  'work.authors': 'author',
  work: 'author',
  'edition.isbn': 'isbn',
  'edition.format': 'format',
  'edition.publisher': 'publisher',
  'edition.dateprinted': 'datePrinted',
  category: 'category',
  status: 'status',
  rating: 'rating',
  notes: 'notes',
  copycondition: 'copyCondition',
  series: 'seriesName',
  'series.name': 'seriesName',
  'series.seriesid': 'seriesName',
  'series.orderlabel': 'seriesOrder',
  'work.genreids': 'genreIds',
};

// Splits a ValidationProblemDetails errors map into messages for form fields
// and messages for keys that are none of them.
export function placeServerErrors(errors: Record<string, string[]> | undefined): {
  fields: FieldErrors;
  general: string[];
} {
  const fields: FieldErrors = {};
  const general: string[] = [];
  for (const [key, messages] of Object.entries(errors ?? {})) {
    // work.genreIds[2] is a message about one genre of the list.
    const field = serverFields[key.toLowerCase().replace(/\[\d+\]$/, '')];
    if (field) fields[field] = messages.join(' ');
    else general.push(...messages);
  }
  return { fields, general };
}
