import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import type { CreateBookRequest } from './addBookRules';
import { formatDate } from './lookupMapping';

type Schemas = components['schemas'];
type IsbnLookupResponse = Schemas['IsbnLookupResponse'];
type Problem = Schemas['ProblemDetails'];
type SeriesMatch = Schemas['SeriesMatch'];

export const followUpTag = 'follow-up';
export const noSignal = 'There is no signal, so nothing was saved.';

export type RowStatus = 'searching' | 'found' | 'notFound';
// A skipped duplicate is done: it stays in the grid, marked, and is not saved.
export type RowAction = 'pending' | 'skipped';

// A suggestion accepted on a row; id is null for a series the save will create by name.
export interface AcceptedSeries {
  id: number | null;
  name: string;
  order: string | null;
}

export interface BulkRow {
  id: number;
  isbn: string;
  title: string;
  subtitle: string | null;
  author: string;
  coverUrl: string | null;
  source: string | null;
  publisher: string | null;
  datePrinted: string | null;
  format: Schemas['BookFormat'] | null;
  description: string | null;
  descriptionSource: Schemas['SynopsisSource'];
  genreIds: number[];
  aiGenreIds: number[];
  seriesSuggestion: SeriesMatch | null;
  acceptedSeries: AcceptedSeries | null;
  status: RowStatus;
  action: RowAction;
  owned: boolean;
  busy: boolean;
  error: string | null;
}

export function unknownTitle(isbn: string): string {
  return `Unknown book - ${isbn}`;
}

export function newRow(id: number, isbn: string): BulkRow {
  return {
    id, isbn, title: '', subtitle: null, author: '', coverUrl: null, source: null, publisher: null,
    datePrinted: null, format: null, description: null, descriptionSource: 'None', genreIds: [],
    aiGenreIds: [], seriesSuggestion: null, acceptedSeries: null,
    status: 'searching', action: 'pending', owned: false, busy: false, error: null,
  };
}

// Comma or ampersand separates co-authors, as on the Blazor page.
export function parseAuthors(raw: string): string[] {
  return raw.split(/[&,]/).map((name) => name.trim()).filter((name) => name !== '');
}

export function hasIsbn(rows: readonly BulkRow[], isbn: string): boolean {
  return rows.some((row) => row.isbn.toLowerCase() === isbn.toLowerCase());
}

// Fills a Searching row from the lookup: an owned edition wins over a match,
// and no match at all is a miss.
export function applyLookup(row: BulkRow, response: IsbnLookupResponse): void {
  const { existing, match } = response;
  if (existing) {
    row.owned = true;
    row.title = existing.title;
    row.subtitle = existing.leadWorkSubtitle;
    row.author = existing.leadWorkAuthorship ?? '';
    row.coverUrl = existing.coverUrl;
    row.source = 'Local library';
    row.publisher = existing.publisher;
    row.datePrinted = existing.datePrinted ? formatDate(existing.datePrinted, existing.datePrintedPrecision) : null;
    row.format = existing.format;
    row.status = 'found';
  } else if (match) {
    row.title = match.title ?? '';
    row.subtitle = match.subtitle;
    row.author = match.author ?? '';
    row.coverUrl = match.coverUrl;
    row.source = match.source;
    row.publisher = match.publisher;
    row.datePrinted = match.datePrinted ? formatDate(match.datePrinted, match.datePrintedPrecision) : null;
    row.format = match.format ?? null;
    row.description = match.description ?? null;
    row.descriptionSource = match.descriptionSource ?? 'None';
    row.genreIds = response.matchedGenreIds.map(Number);
    row.aiGenreIds = response.aiGenreIds.map(Number);
    row.seriesSuggestion = response.seriesSuggestion;
    row.status = 'found';
  } else applyMiss(row);
}

export function applyMiss(row: BulkRow): void {
  row.title = unknownTitle(row.isbn);
  row.status = 'notFound';
}

function textOrNull(text: string | null): string | null {
  return text === null || text.trim() === '' ? null : text.trim();
}

// The Blazor defaults: Fiction, Unread, no rating, a Good copy, a trade
// paperback when the lookup found no format, and "Unknown" without an author.
export function createRequest(row: BulkRow, followUp: boolean): CreateBookRequest {
  const title = row.title.trim() === '' ? unknownTitle(row.isbn) : row.title.trim();
  const authors = parseAuthors(row.author);
  return {
    title,
    category: 'Fiction',
    status: 'Unread',
    rating: 0,
    notes: null,
    defaultCoverArtUrl: row.coverUrl,
    work: {
      title: null,
      subtitle: textOrNull(row.subtitle),
      firstPublished: null,
      authors: authors.length === 0 ? ['Unknown'] : authors,
      contributors: [],
      genreIds: row.genreIds,
      synopsis: row.description,
      synopsisSource: row.descriptionSource,
    },
    collection: null,
    edition: {
      isbn: row.isbn,
      format: row.format ?? 'TradePaperback',
      editionNumber: null,
      datePrinted: row.datePrinted,
      publisher: row.publisher,
      coverUrl: null,
    },
    copyCondition: 'Good',
    series: row.acceptedSeries && {
      seriesId: row.acceptedSeries.id,
      name: row.acceptedSeries.id === null ? row.acceptedSeries.name : null,
      orderLabel: row.acceptedSeries.order,
    },
    tags: followUp ? [followUpTag] : [],
  };
}

function refusal(error: unknown, status: number): string {
  const problem = error as Problem | undefined;
  return problem?.detail ?? `The server answered ${status}.`;
}

// One save, as the Blazor page orders it: a copy onto the edition the ISBN
// already has (an ISBN accepted earlier in the session, or an owned one), else
// a new book. Sets row.error on a refusal; true when it was saved.
export async function saveRow(client: Pick<ApiClient, 'POST'>, row: BulkRow, followUp: boolean): Promise<boolean> {
  row.busy = true;
  row.error = null;
  try {
    const tags = followUp ? [followUpTag] : [];
    const copy = await client.POST('/api/books/scanned-copies', { body: { isbn: row.isbn, tags } });
    if (copy.data) return true;
    if (copy.response.status !== 404) {
      row.error = refusal(copy.error, copy.response.status);
      return false;
    }
    const book = await client.POST('/api/books', { body: createRequest(row, followUp) });
    if (book.data) return true;
    row.error = refusal(book.error, book.response.status);
    return false;
  } catch {
    row.error = noSignal;
    return false;
  } finally {
    row.busy = false;
  }
}

// As on the Blazor page, only a series the book lookup found (one already in
// the library, or a new one) can be accepted; the local guesses are information.
export function canAcceptSeries(suggestion: SeriesMatch): boolean {
  return (suggestion.reason === 'ApiMatchExisting' || suggestion.reason === 'ApiMatchNewSeries') && !!suggestion.seriesName;
}

// Accept is the commit gesture, so a new series is created now and its id kept;
// if that fails the id stays null and the save creates the series by name.
export async function acceptSeries(client: Pick<ApiClient, 'POST'>, row: BulkRow): Promise<void> {
  const suggestion = row.seriesSuggestion;
  if (!suggestion || !canAcceptSeries(suggestion)) return;
  const name = suggestion.seriesName!;
  const display = suggestion.suggestedOrderDisplay?.trim();
  const order = display ? display : suggestion.suggestedOrder;
  const accepted: AcceptedSeries = {
    id: suggestion.seriesId == null ? null : Number(suggestion.seriesId),
    name,
    order: order == null ? null : String(order),
  };
  row.acceptedSeries = accepted;
  if (accepted.id !== null) return;
  try {
    const { data } = await client.POST('/api/series', {
      body: { name, author: null, type: suggestion.seriesType ?? 'Series', expectedCount: null, description: null },
    });
    if (data) accepted.id = Number(data.id);
  } catch {
    accepted.id = null;
  }
}

export function undoSeries(row: BulkRow): void {
  row.acceptedSeries = null;
}

export type IsbnPhoto = { isbn: string } | { failure: string };

// The server reads the ISBN off the photo; what comes back is checked here too,
// as an ISBN is 10 or 13 letters and digits once the punctuation is gone.
export async function readIsbnPhoto(
  client: Pick<ApiClient, 'POST'>,
  photo: Blob,
  provider: Schemas['AIProvider'] | null,
): Promise<IsbnPhoto> {
  const form = new FormData();
  form.append('photo', photo, 'photo.jpg');
  try {
    const { data, error, response } = await client.POST('/api/lookups/photo/isbn', {
      params: { query: provider ? { provider } : {} },
      body: { photo: photo as unknown as Schemas['IFormFile'] },
      bodySerializer: () => form,
    });
    if (data) {
      const isbn = data.isbn.replace(/[^0-9a-z]/gi, '');
      return isbn.length === 10 || isbn.length === 13
        ? { isbn }
        : { failure: 'That did not look like an ISBN. Try again with clearer framing.' };
    }
    if (response.status === 422 || response.status === 503) {
      return { failure: (error as Problem | undefined)?.detail ?? 'Could not find an ISBN in the photo. Try again with clearer framing.' };
    }
    return { failure: refusal(error, response.status) };
  } catch {
    return { failure: 'There is no signal, so the photo could not be read.' };
  }
}

export function statusChip(row: BulkRow): { label: string; color: string } {
  if (row.owned && row.action === 'skipped') return { label: 'Duplicate', color: 'default' };
  if (row.owned) return { label: 'In library', color: 'warning' };
  if (row.status === 'found') return { label: 'Found', color: 'info' };
  if (row.status === 'notFound') return { label: 'Not found', color: 'error' };
  return { label: 'Searching...', color: 'default' };
}

export function canAcceptAll(rows: readonly BulkRow[]): boolean {
  return acceptable(rows).length > 0;
}

function acceptable(rows: readonly BulkRow[]): BulkRow[] {
  return rows.filter((row) => row.status === 'found' && row.action === 'pending' && !row.owned);
}

// Every Found, pending, not-owned row in grid order, stopping at the first refusal.
export async function acceptAll(rows: readonly BulkRow[], accept: (row: BulkRow) => Promise<boolean>): Promise<void> {
  for (const row of acceptable(rows)) {
    if (!(await accept(row))) return;
  }
}
