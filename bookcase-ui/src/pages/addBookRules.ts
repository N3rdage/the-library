import type { components } from '../api/schema';

type Schemas = components['schemas'];

export type BookFormat = Schemas['BookFormat'];
export type BookStatus = Schemas['BookStatus'];
export type BookCategory = Schemas['BookCategory'];
export type BookCondition = Schemas['BookCondition'];
export type SynopsisSource = Schemas['SynopsisSource'];
export type CreateBookRequest = Schemas['CreateBookRequest'];
export type WorkSearchResult = Schemas['WorkSearchResult'];
export type Contributor = Schemas['ContributorInput'];

// One work of a collection: a new one typed in, or an existing one (attachedWorkId
// set) shown by its title and author while its own fields are kept but not sent.
export interface WorkRow {
  // Client-only: tells rows apart across removals; never sent, never stored in a draft.
  id: string;
  attachedWorkId: number | null;
  attachedAuthor: string;
  title: string;
  subtitle: string;
  firstPublished: string;
  authors: string[];
  genreIds: number[];
}

export type RowField = 'title' | 'subtitle' | 'firstPublished' | 'authors' | 'genreIds';
export type RowFieldErrors = Partial<Record<RowField, string>>;
// Keyed by WorkRow.id, so a row's errors stay with it when another row is removed.
export type RowErrors = Record<string, RowFieldErrors>;

export interface AddBookForm {
  title: string;
  subtitle: string;
  authors: string[];
  // The photo's editors, illustrators and other credits that are not authors.
  contributors: Contributor[];
  // Pre-1974 books have none: the ISBN is neither asked for nor sent.
  noIsbn: boolean;
  isbn: string;
  format: BookFormat;
  publisher: string;
  datePrinted: string;
  editionNumber: string;
  // The cover a lookup found; sent as the book's default cover.
  coverUrl: string;
  // The edition's own cover; blank leaves the edition without one.
  editionCoverUrl: string;
  // Blank takes the book's title.
  workTitle: string;
  firstPublished: string;
  synopsis: string;
  // The synopsis a lookup found and where it came from, kept to tell it from an edit.
  foundSynopsis: string;
  foundSynopsisSource: SynopsisSource;
  category: BookCategory;
  status: BookStatus;
  rating: number;
  notes: string;
  copyCondition: BookCondition;
  seriesId: number | null;
  seriesName: string;
  seriesOrder: string;
  genreIds: number[];
  isCollection: boolean;
  rows: WorkRow[];
  singleAuthor: boolean;
  singleGenre: boolean;
  sharedAuthors: string[];
  sharedGenreIds: number[];
}

export type FormField = keyof AddBookForm;
export type FieldErrors = Partial<Record<FormField, string>>;

export const formats: BookFormat[] = ['Hardcover', 'TradePaperback', 'MassMarketPaperback', 'LargePrint'];
export const formatItems = formats.map((value) => ({ value, title: value.replace(/([a-z])([A-Z])/g, '$1 $2') }));
export const statuses: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];
export const categories: BookCategory[] = ['Fiction', 'NonFiction'];
export const categoryItems = categories.map((value) => ({ value, title: value === 'NonFiction' ? 'Non-Fiction' : value }));
export const conditions: BookCondition[] = ['AsNew', 'Fine', 'VeryGood', 'Good', 'Fair', 'Poor'];
export const conditionItems = conditions.map((value) => ({ value, title: value.replace(/([a-z])([A-Z])/g, '$1 $2') }));
export const ratings = [0, 1, 2, 3, 4, 5];
export const contributorRoles: Contributor['role'][] = [
  'Editor',
  'Translator',
  'Illustrator',
  'Adaptor',
  'Compiler',
  'Foreword',
  'Contributor',
];

let rowCount = 0;

export function emptyRow(): WorkRow {
  return { id: `row-${++rowCount}`, attachedWorkId: null, attachedAuthor: '', title: '', subtitle: '', firstPublished: '', authors: [], genreIds: [] };
}

// The form as a draft is stored: without the row ids, which a restore hands out again.
export function draftJson(form: AddBookForm): string {
  return JSON.stringify(form, (key, value) => (key === 'id' ? undefined : value));
}

export function withRowIds(rows: Omit<WorkRow, 'id'>[]): WorkRow[] {
  return rows.map((row) => ({ ...row, id: emptyRow().id }));
}

export function emptyForm(): AddBookForm {
  return {
    title: '',
    subtitle: '',
    authors: [],
    contributors: [],
    noIsbn: false,
    isbn: '',
    format: 'TradePaperback',
    publisher: '',
    datePrinted: '',
    editionNumber: '',
    coverUrl: '',
    editionCoverUrl: '',
    workTitle: '',
    firstPublished: '',
    synopsis: '',
    foundSynopsis: '',
    foundSynopsisSource: 'None',
    category: 'Fiction',
    status: 'Unread',
    rating: 0,
    notes: '',
    copyCondition: 'Good',
    seriesId: null,
    seriesName: '',
    seriesOrder: '',
    genreIds: [],
    isCollection: false,
    rows: [emptyRow()],
    singleAuthor: false,
    singleGenre: false,
    sharedAuthors: [],
    sharedGenreIds: [],
  };
}

export function attachWork(row: WorkRow, work: WorkSearchResult): void {
  row.attachedWorkId = Number(work.id);
  row.attachedAuthor = work.authorName;
  row.title = work.title;
}

export function detachWork(row: WorkRow): void {
  row.attachedWorkId = null;
  row.attachedAuthor = '';
}

function distinctNames(names: string[]): string[] {
  const seen = new Set<string>();
  const kept: string[] = [];
  for (const name of names.map((n) => n.trim())) {
    if (name !== '' && !seen.has(name.toLowerCase())) {
      seen.add(name.toLowerCase());
      kept.push(name);
    }
  }
  return kept;
}

// As on the Blazor page, turning a shared list on starts it from what the rows
// hold, and turning it off gives every row a copy of it, so nothing typed is lost.
export function setSingleAuthor(form: AddBookForm, on: boolean): void {
  if (on) form.sharedAuthors = distinctNames(form.rows.flatMap((row) => row.authors));
  else form.rows.forEach((row) => (row.authors = [...form.sharedAuthors]));
  form.singleAuthor = on;
}

export function setSingleGenre(form: AddBookForm, on: boolean): void {
  if (on) form.sharedGenreIds = [...new Set(form.rows.flatMap((row) => row.genreIds))];
  else form.rows.forEach((row) => (row.genreIds = [...form.sharedGenreIds]));
  form.singleGenre = on;
}

// The Blazor Add page's limits (BookFormViewModel, WorkFormViewModel and
// EditionFormViewModel): a 10- or 13-digit ISBN, text lengths, rating 0 to 5.
const isbnShape = /^(97(8|9))?\d{9}(\d|X|x)$/;
const titleMax = 300;
const publisherMax = 200;
const notesMax = 500;
const synopsisMax = 4000;
const editionNumberShape = /^[1-9]\d?$/;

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
  // A collection's works carry the subtitle and the authors; the server says what is missing.
  if (!form.isCollection) {
    if (form.subtitle.length > titleMax) errors.subtitle = `The subtitle can be at most ${titleMax} characters.`;
    // A book needs somebody credited, of any role: an author, an editor, a translator and so on.
    const credited =
      distinctNames(form.authors).length > 0 || form.contributors.some((contributor) => contributor.name.trim() !== '');
    if (!credited) errors.authors = 'Enter an author or another contributor.';
  }
  if (!form.noIsbn && form.isbn.trim() !== '' && !isbnShape.test(normaliseIsbn(form.isbn))) {
    errors.isbn = 'Enter a valid 10- or 13-digit ISBN.';
  }
  if (!form.isCollection && form.workTitle.length > titleMax) {
    errors.workTitle = `The work title can be at most ${titleMax} characters.`;
  }
  if (form.publisher.length > publisherMax) errors.publisher = `The publisher can be at most ${publisherMax} characters.`;
  if (form.editionNumber.trim() !== '' && !editionNumberShape.test(form.editionNumber.trim())) {
    errors.editionNumber = 'The edition number is a whole number from 1 to 99.';
  }
  if (!form.isCollection && form.synopsis.length > synopsisMax) {
    errors.synopsis = `The synopsis can be at most ${synopsisMax} characters.`;
  }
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

function listOrNull<T>(items: T[]): T[] | null {
  return items.length > 0 ? [...items] : null;
}

// A chosen existing series travels by id alone; a new one by its name, which
// the server finds or creates. No series at all is null.
function seriesRequest(form: AddBookForm): CreateBookRequest['series'] {
  const name = form.seriesName.trim();
  if (name === '') return null;
  return { seriesId: form.seriesId, name: form.seriesId === null ? name : null, orderLabel: textOrNull(form.seriesOrder) };
}

type RowRequest = NonNullable<NonNullable<CreateBookRequest['collection']>['rows']>[number];

// An attached work travels by id alone; a new one by its fields, its authors and
// genres left out when a shared list stands in for them.
function rowRequest(row: WorkRow, form: AddBookForm): RowRequest {
  const attached = row.attachedWorkId !== null;
  return {
    attachedWorkId: row.attachedWorkId,
    title: attached ? null : textOrNull(row.title),
    subtitle: attached ? null : textOrNull(row.subtitle),
    firstPublished: attached ? null : textOrNull(row.firstPublished),
    authors: attached || form.singleAuthor ? null : listOrNull(distinctNames(row.authors)),
    contributors: null,
    genreIds: attached || form.singleGenre ? null : listOrNull(row.genreIds),
  };
}

export function collectionRequest(form: AddBookForm): NonNullable<CreateBookRequest['collection']> {
  return {
    rows: form.rows.map((row) => rowRequest(row, form)),
    singleAuthor: form.singleAuthor,
    singleGenre: form.singleGenre,
    sharedAuthors: form.singleAuthor ? listOrNull(distinctNames(form.sharedAuthors)) : null,
    sharedGenreIds: form.singleGenre ? listOrNull(form.sharedGenreIds) : null,
  };
}

const lineBreaks = /\r\n/g;

// Text a lookup found and left alone keeps its source; anything edited or typed is Manual.
function synopsisSource(form: AddBookForm): SynopsisSource {
  const text = form.synopsis.replace(lineBreaks, '\n').trim();
  if (text === '') return 'None';
  const unchanged = text === form.foundSynopsis.replace(lineBreaks, '\n').trim();
  return unchanged && form.foundSynopsisSource !== 'None' ? form.foundSynopsisSource : 'Manual';
}

function workRequest(form: AddBookForm): CreateBookRequest['work'] {
  return {
    title: textOrNull(form.workTitle),
    subtitle: textOrNull(form.subtitle),
    firstPublished: textOrNull(form.firstPublished),
    authors: distinctNames(form.authors),
    contributors: listOrNull(form.contributors),
    genreIds: listOrNull(form.genreIds),
    synopsis: textOrNull(form.synopsis),
    synopsisSource: synopsisSource(form),
  };
}

export function toRequest(form: AddBookForm): CreateBookRequest {
  return {
    title: form.title.trim(),
    category: form.category,
    status: form.status,
    rating: form.rating,
    notes: textOrNull(form.notes),
    defaultCoverArtUrl: textOrNull(form.coverUrl),
    work: form.isCollection ? null : workRequest(form),
    collection: form.isCollection ? collectionRequest(form) : null,
    edition: {
      isbn: form.noIsbn ? null : textOrNull(normaliseIsbn(form.isbn)),
      format: form.format,
      editionNumber: form.editionNumber.trim() === '' ? null : Number(form.editionNumber),
      datePrinted: textOrNull(form.datePrinted),
      publisher: textOrNull(form.publisher),
      coverUrl: textOrNull(form.editionCoverUrl),
    },
    copyCondition: form.copyCondition,
    series: seriesRequest(form),
  };
}

export type FillPlaceholderRequest = Schemas['FillPlaceholderRequest'];

// The volume a placeholder lookup asks about: a chosen existing series and a
// whole-number order. A collection, or a book with no ISBN, has nothing to fill one with.
export function placeholderOrder(form: AddBookForm): number | null {
  const order = form.seriesOrder.trim();
  if (form.seriesId === null || form.isCollection || form.noIsbn || !/^\d{1,6}$/.test(order)) return null;
  return Number(order) || null;
}

// What filling a placeholder takes from the form, as a new book's save would: the
// titles, the authors and credits, and the edition's details and covers.
export function toFillRequest(form: AddBookForm): FillPlaceholderRequest {
  return {
    title: form.title.trim(),
    workTitle: textOrNull(form.workTitle),
    subtitle: textOrNull(form.subtitle),
    authors: distinctNames(form.authors),
    contributors: listOrNull(form.contributors),
    isbn: textOrNull(normaliseIsbn(form.isbn)),
    format: form.format,
    datePrinted: textOrNull(form.datePrinted),
    publisher: textOrNull(form.publisher),
    coverUrl: textOrNull(form.coverUrl),
    editionCoverUrl: textOrNull(form.editionCoverUrl),
  };
}

const serverFields: Record<string, FormField> = {
  title: 'title',
  'work.title': 'workTitle',
  'work.subtitle': 'subtitle',
  'work.authors': 'authors',
  work: 'authors',
  'edition.isbn': 'isbn',
  'edition.format': 'format',
  'edition.editionnumber': 'editionNumber',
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
  defaultcoverarturl: 'coverUrl',
  'edition.coverurl': 'editionCoverUrl',
  'work.synopsis': 'synopsis',
  'work.firstpublished': 'firstPublished',
};

const rowFields: Record<string, RowField> = {
  title: 'title',
  subtitle: 'subtitle',
  firstpublished: 'firstPublished',
  authors: 'authors',
  genreids: 'genreIds',
};

// collection.rows[2].firstPublished is about that field of the third row.
const rowKeyPattern = /^collection\.rows\[(\d+)\]\.(\w+)(\[\d+\])?$/i;

// Splits a ValidationProblemDetails errors map into messages for form fields,
// for fields of a collection's rows, and for keys that are none of them.
// The server names a row by its place in the request, which is its place in formRows.
export function placeServerErrors(errors: Record<string, string[]> | undefined, formRows: WorkRow[] = []): {
  fields: FieldErrors;
  rows: RowErrors;
  general: string[];
} {
  const fields: FieldErrors = {};
  const rows: RowErrors = {};
  const general: string[] = [];
  for (const [key, messages] of Object.entries(errors ?? {})) {
    const [, index, name] = rowKeyPattern.exec(key) ?? [];
    const rowField = name ? rowFields[name.toLowerCase()] : undefined;
    const row = formRows[Number(index)];
    if (row && rowField) {
      (rows[row.id] ??= {})[rowField] = messages.join(' ');
      continue;
    }
    // work.genreIds[2] is a message about one genre of the list.
    const field = serverFields[key.toLowerCase().replace(/\[\d+\]$/, '')];
    if (field) fields[field] = messages.join(' ');
    else general.push(...messages);
  }
  return { fields, rows, general };
}
