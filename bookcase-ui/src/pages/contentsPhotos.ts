import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';

type Schemas = components['schemas'];
type Client = Pick<ApiClient, 'POST'>;
export type ContentsPhotosReading = Schemas['ContentsPhotosResponse'];
export type ContentsPhotoLine = Schemas['ContentsPhotoLine'];
export type BatchRow = Schemas['CollectionRowRequest'];

// A contents page can run over more than one photo.
export const maxContentsPhotos = 4;

function multipart(photos: Blob[]): FormData {
  const data = new FormData();
  photos.forEach((photo, index) => data.append('photos', photo, `photos-${index + 1}.jpg`));
  return data;
}

export type ContentsPhotosResult = { found: ContentsPhotosReading } | { failure: string };

export async function readContentsPhotos(client: Client, bookId: number, photos: Blob[]): Promise<ContentsPhotosResult> {
  try {
    const { data, error, response } = await client.POST('/api/books/{bookId}/contents/photos', {
      params: { path: { bookId } },
      body: { photos: [] },
      bodySerializer: () => multipart(photos),
    });
    if (data) return { found: data };
    return { failure: problemText(error) || `Could not read the photos. The server answered ${response.status}.` };
  } catch {
    return { failure: 'Could not read the photos. Check your connection and try again.' };
  }
}

// A line that matched a work already in the library attaches that work by id; a
// new line is created with its one author.
export function batchRow(line: ContentsPhotoLine, title: string, author: string): BatchRow {
  const none = { subtitle: null, firstPublished: null, contributors: null, genreIds: null };
  if (line.status === 'ExistingWork') return { ...none, attachedWorkId: line.matchedWorkId, title: null, authors: null };
  return { ...none, attachedWorkId: null, title: title.trim(), authors: [author.trim()] };
}
