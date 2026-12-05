import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import type { CreateBookRequest } from './addBookRules';
import { formatDate } from './lookupMapping';

type Schemas = components['schemas'];
type IsbnLookupResponse = Schemas['IsbnLookupResponse'];
type Problem = Schemas['ProblemDetails'];

export const followUpTag = 'follow-up';
export const noSignal = 'There is no signal, so nothing was saved.';

export type RowStatus = 'searching' | 'found' | 'notFound';
// A skipped duplicate is done: it stays in the grid, marked, and is not saved.
export type RowAction = 'pending' | 'skipped';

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
    series: null,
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
