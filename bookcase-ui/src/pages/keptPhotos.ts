import type { ApiClient } from '../api/client';
import { kindItems, uploadEditionImage, type EditionImageKind } from './editionImages';

type Client = Pick<ApiClient, 'GET' | 'POST'>;

// A lookup photo the user chose to keep as an image of the edition being added.
export interface KeptPhoto {
  photo: Blob;
  kind: EditionImageKind;
}

const kinds = new Set<string>(kindItems.map((item) => item.value));

export function isKeptKind(value: unknown): value is EditionImageKind {
  return typeof value === 'string' && kinds.has(value);
}

// The save response names the book only, and a new book has one edition, so
// that edition is found from the book. The book is already saved, so every
// failure is reported as a warning and never undoes it; the other photos still
// upload. Resolves to the warning to show, or null when there was nothing to
// keep or all of it worked.
export async function keepPhotosAfterSave(client: Client, bookId: number, kept: readonly KeptPhoto[]): Promise<string | null> {
  if (kept.length === 0) return null;
  const unsaved = 'The book was saved, but its photos were not kept';
  const later = 'You can add them from the book later.';
  let editionId: number | undefined;
  try {
    const { data } = await client.GET('/api/books/{bookId}', { params: { path: { bookId } } });
    editionId = data?.editions[0] ? Number(data.editions[0].id) : undefined;
  } catch {
    editionId = undefined;
  }
  if (editionId === undefined) return `${unsaved} because the book's edition could not be found. ${later}`;
  const failures: string[] = [];
  for (const { photo, kind } of kept) {
    const failure = await uploadEditionImage(client, editionId, photo, { kind, caption: '', copyId: null });
    if (failure) failures.push(failure);
  }
  if (failures.length === 0) return null;
  return `The book was saved, but ${failures.length} of ${kept.length} photos were not kept. ${failures[0]} ${later}`;
}
