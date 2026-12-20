import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';

type Schemas = components['schemas'];
type Client = Pick<ApiClient, 'POST' | 'PUT' | 'DELETE'>;
export type EditionImage = Schemas['EditionImageDetail'];
export type EditionImageKind = Schemas['EditionImageKind'];

// Edition.MaxImages and EditionImage.CaptionMaxLength on the server.
export const maxEditionImages = 12;
export const maxCaptionLength = 200;

const kindLabels: Record<EditionImageKind, string> = {
  Front: 'Front',
  Back: 'Back',
  Spine: 'Spine',
  TitlePage: 'Title page',
  Inscription: 'Inscription',
  Plate: 'Plate',
  Other: 'Other',
};

export const kindItems = (Object.keys(kindLabels) as EditionImageKind[]).map((value) => ({ value, title: kindLabels[value] }));

export function kindLabel(kind: EditionImageKind): string {
  return kindLabels[kind];
}

export function inOrder(images: readonly EditionImage[] | null | undefined): EditionImage[] {
  return [...(images ?? [])].sort((a, b) => Number(a.sortOrder) - Number(b.sortOrder));
}

// The ids in their order after moving the image at `from` one place along.
export function movedIds(images: readonly EditionImage[], from: number, step: -1 | 1): number[] {
  const ids = images.map((image) => Number(image.id));
  const to = from + step;
  if (to < 0 || to >= ids.length) return ids;
  [ids[from], ids[to]] = [ids[to]!, ids[from]!];
  return ids;
}

export interface ImageLabel {
  kind: EditionImageKind;
  caption: string;
  copyId: number | null;
}

// Resolves to null when it worked, else the words to show: the server's reason,
// or that it could not be reached.
export type ImageFailure = string | null;

async function attempt(what: string, call: () => Promise<{ error?: unknown; response: Response }>): Promise<ImageFailure> {
  try {
    const { error, response } = await call();
    if (response.ok) return null;
    const reason = problemText(error).replace(/\.$/, '') || `the server answered ${response.status}`;
    return `Could not ${what} (${reason}).`;
  } catch {
    return `Could not ${what}. Check your connection and try again.`;
  }
}

function captionOrNull(caption: string): string | null {
  return caption.trim() === '' ? null : caption.trim();
}

export function uploadEditionImage(client: Pick<Client, 'POST'>, editionId: number, photo: Blob, label: ImageLabel): Promise<ImageFailure> {
  return attempt('add the image', () =>
    client.POST('/api/editions/{editionId}/images', {
      params: { path: { editionId } },
      body: { image: '', kind: label.kind, caption: captionOrNull(label.caption), copyId: label.copyId },
      bodySerializer: () => {
        const data = new FormData();
        data.append('image', photo, 'image.jpg');
        data.append('kind', label.kind);
        const caption = captionOrNull(label.caption);
        if (caption !== null) data.append('caption', caption);
        if (label.copyId !== null) data.append('copyId', String(label.copyId));
        return data;
      },
    }),
  );
}

export function relabelEditionImage(client: Client, editionId: number, imageId: number, label: ImageLabel): Promise<ImageFailure> {
  return attempt('save the image', () =>
    client.PUT('/api/editions/{editionId}/images/{imageId}', {
      params: { path: { editionId, imageId } },
      body: { kind: label.kind, caption: captionOrNull(label.caption), copyId: label.copyId },
    }),
  );
}

export function removeEditionImage(client: Client, editionId: number, imageId: number): Promise<ImageFailure> {
  return attempt('remove the image', () =>
    client.DELETE('/api/editions/{editionId}/images/{imageId}', { params: { path: { editionId, imageId } } }),
  );
}

export function useEditionImageAsCover(client: Client, editionId: number, imageId: number): Promise<ImageFailure> {
  return attempt('use the image as the cover', () =>
    client.POST('/api/editions/{editionId}/images/{imageId}/cover', { params: { path: { editionId, imageId } } }),
  );
}

export function reorderEditionImages(client: Client, editionId: number, imageIds: number[]): Promise<ImageFailure> {
  return attempt('move the image', () =>
    client.PUT('/api/editions/{editionId}/image-order', { params: { path: { editionId } }, body: { imageIds } }),
  );
}
