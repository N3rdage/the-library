import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';
import type { AddBookForm } from './addBookRules';
import type { BookSearchCandidate } from './lookupMapping';
import { isKeptKind, type KeptPhoto } from './keptPhotos';

type Schemas = components['schemas'];
type Client = Pick<ApiClient, 'GET' | 'POST'>;
type Hints = Schemas['BookCandidateHints'];
export type PhotoLookup = Schemas['PhotoLookupResponse'];
export interface PhotoAnswers {
  year: number | null;
  format: AddBookForm['format'] | null;
}

// BookPhotoMatcher.MaxPhotos on the server.
export const maxPhotos = 4;

export interface StoredPhotos {
  lookup: Blob[];
  cover: Blob | null;
  // Lookup photos ticked to keep as images of the edition; they outlive the
  // lookup, which clears its list once a match is used.
  kept: KeptPhoto[];
}

export const noPhotos: StoredPhotos = { lookup: [], cover: null, kept: [] };
export const photosLostMessage = 'Your chosen photos could not be restored. Please choose them again.';

export type PhotoReading = { found: PhotoLookup } | { failure: string };

function multipart(field: string, blobs: Blob[]): FormData {
  const data = new FormData();
  blobs.forEach((blob, index) => data.append(field, blob, `${field}-${index + 1}.jpg`));
  return data;
}

// By tag rather than instanceof: a Blob read back from IndexedDB can come from
// another realm's constructor.
function isBlob(value: unknown): value is Blob {
  return Object.prototype.toString.call(value) === '[object Blob]';
}

// A stored photo that is not a Blob again means the browser could not keep it.
export function restorePhotos(stored: unknown): { photos: StoredPhotos; lost: boolean } {
  const candidate = stored as Partial<StoredPhotos> | undefined;
  const lookup = Array.isArray(candidate?.lookup) ? candidate.lookup : [];
  const cover = candidate?.cover ?? null;
  // A draft may carry no kept list at all; that reads as none kept.
  const kept = Array.isArray(candidate?.kept) ? candidate.kept : [];
  const valid =
    lookup.every(isBlob) && (cover === null || isBlob(cover)) && kept.every((one) => isBlob(one?.photo) && isKeptKind(one.kind));
  return valid ? { photos: { lookup, cover, kept }, lost: false } : { photos: noPhotos, lost: true };
}

export async function readPhotos(client: Client, photos: Blob[]): Promise<PhotoReading> {
  const { data, error, response } = await client.POST('/api/lookups/photo', {
    body: { photos: [] },
    bodySerializer: () => multipart('photos', photos),
  });
  if (data) return { found: data };
  if (response.status === 422) return { failure: problemText(error) || 'The photo could not be read.' };
  if (response.status === 503) return { failure: 'Photo reading is not available because no AI provider is set up.' };
  if (response.status === 400) return { failure: problemText(error) || 'The photos were not accepted.' };
  return { failure: `The server answered ${response.status}. Your draft is kept.` };
}

// The server owns the ranking, so the candidates go back with the year and
// format the user answered, as the Blazor page does.
export async function rankCandidates(
  client: Client,
  found: PhotoLookup,
  answers: PhotoAnswers,
): Promise<BookSearchCandidate[] | null> {
  if (!found.hints) return null;
  const hints: Hints = { ...found.hints, year: found.hints.year ?? answers.year, format: answers.format };
  const { data } = await client.POST('/api/lookups/photo/rank', { body: { candidates: found.candidates, hints } });
  return data ?? null;
}

// What the photo said and what the user answered describe the book in hand,
// so they fill the blanks whichever candidate is picked.
export function formFromPhoto(hints: Hints | null, answers: PhotoAnswers): Partial<AddBookForm> {
  const year = hints?.year ?? answers.year;
  return {
    ...(hints?.publisher ? { publisher: hints.publisher } : {}),
    ...(year == null ? {} : { datePrinted: String(year) }),
    ...(answers.format ? { format: answers.format } : {}),
  };
}

// "None of these": what the photo said, then the year and format the user answered.
// The server returns only the readings it was confident of (at or above
// BookPhotoMatcher.MinConfidence, the Blazor page's rule), so all of them are used.
// A collection's works carry the subtitle and the credits, so it gets none of them.
export function formFromReading(
  reading: Schemas['PhotoReadingResponse'],
  answers: PhotoAnswers,
  isCollection: boolean,
): Partial<AddBookForm> {
  const year = reading.year ?? answers.year;
  const text: Record<string, string | null | undefined> = {
    title: reading.title,
    isbn: reading.isbn,
    publisher: reading.publisher,
    datePrinted: year == null ? null : String(year),
    editionNumber: reading.editionNumber == null ? null : String(reading.editionNumber),
    ...(isCollection ? {} : { subtitle: reading.subtitle }),
  };
  return {
    ...Object.fromEntries(Object.entries(text).filter(([, value]) => value)),
    ...(answers.format ? { format: answers.format } : {}),
    ...(isCollection || reading.authors.length === 0 ? {} : { authors: [...reading.authors] }),
    ...(isCollection || reading.contributors.length === 0
      ? {}
      : { contributors: reading.contributors.map(({ name, role }) => ({ name, role })) }),
  };
}

// One line saying what the model read, so a photo read badly can be told from
// a search that went badly. Empty fields are left out.
export function readingSummary(reading: Schemas['PhotoReadingResponse']): string {
  const title = [reading.title, reading.subtitle].filter(Boolean).join(': ');
  const authors = reading.authors.length > 0 ? `by ${reading.authors.join(', ')}` : '';
  const credits = reading.contributors.map(({ name, role }) => `${name} (${role})`).join(', ');
  const imprint = [reading.publisher, reading.year == null ? null : String(reading.year)].filter(Boolean).join(', ');
  const parts = [title, authors, credits, imprint].filter(Boolean);
  return parts.length > 0
    ? `Read from the photo: ${parts.join('; ')}`
    : 'Nothing was read from the photo with confidence.';
}

// The book is already saved, so a failed upload is reported and never undoes
// it. Resolves to the warning to show, or null when there was nothing to
// upload or it worked.
export async function uploadCoverAfterSave(client: Client, bookId: number, cover: Blob | null): Promise<string | null> {
  if (!cover) return null;
  const unsaved = 'The book was saved, but its cover photo was not uploaded';
  try {
    const { error, response } = await client.POST('/api/books/{bookId}/cover', {
      params: { path: { bookId } },
      body: { cover: [] },
      bodySerializer: () => multipart('cover', [cover]),
    });
    if (response.ok) return null;
    const reason = problemText(error).replace(/\.$/, '') || `the server answered ${response.status}`;
    return `${unsaved} (${reason}). You can add it from the book later.`;
  } catch {
    return `${unsaved} because there is no signal. You can add it from the book later.`;
  }
}

export type EditionCoverFailure = { reason: string } | { offline: true };

// Sets the photo as the edition's own cover. Resolves to null when it worked,
// else why not: the server's reason, or that it could not be reached.
export async function uploadEditionCover(
  client: Client,
  editionId: number,
  cover: Blob,
): Promise<EditionCoverFailure | null> {
  try {
    const { error, response } = await client.POST('/api/editions/{editionId}/cover', {
      params: { path: { editionId } },
      body: { cover: [] },
      bodySerializer: () => multipart('cover', [cover]),
    });
    if (response.ok) return null;
    return { reason: problemText(error).replace(/\.$/, '') || `the server answered ${response.status}` };
  } catch {
    return { offline: true };
  }
}

// The edition is already saved, so a failed upload is reported and never undoes
// it. Resolves to the warning to show, or null when there was nothing to upload
// or it worked.
export async function uploadEditionCoverAfterSave(
  client: Client,
  editionId: number,
  cover: Blob | null,
): Promise<string | null> {
  if (!cover) return null;
  const failure = await uploadEditionCover(client, editionId, cover);
  if (!failure) return null;
  const unsaved = 'The edition was saved, but its cover photo was not uploaded';
  return 'offline' in failure
    ? `${unsaved} because there is no signal. You can add it from the book later.`
    : `${unsaved} (${failure.reason}). You can add it from the book later.`;
}
