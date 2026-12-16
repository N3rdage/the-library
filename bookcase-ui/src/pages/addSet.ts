import type { components } from '../api/schema';

type Schemas = components['schemas'];
export type AddBookSetRequest = Schemas['AddBookSetRequest'];
export type PreviewBookSetRequest = Schemas['PreviewBookSetRequest'];
export type BookSetPreview = Schemas['BookSetPreview'];
type SeriesType = Schemas['SeriesType'];
type Contributor = Schemas['ContributorInput'];

export const setRoles: Contributor['role'][] = ['Author', 'Editor'];

export const rangeHint = 'Volumes you own, for example 1-22, or 1 to 180 except 7, 41, or 1-5, 8, 10-12.';

export interface SetForm {
  seriesId: number | null;
  seriesName: string;
  seriesType: SeriesType;
  contributors: Contributor[];
  publisher: string;
  format: AddBookSetRequest['format'];
  condition: AddBookSetRequest['condition'];
  category: AddBookSetRequest['category'];
  range: string;
  expectedCount: string;
  coverUrl: string;
}

export function emptySetForm(seriesId: number | null = null): SetForm {
  return {
    seriesId,
    seriesName: '',
    seriesType: 'Series',
    contributors: [],
    publisher: '',
    format: 'Hardcover',
    condition: 'Good',
    category: 'Fiction',
    range: '',
    expectedCount: '',
    coverUrl: '',
  };
}

// An existing series is sent by id alone; a new one by name.
export function hasSeries(form: SetForm): boolean {
  return form.seriesId !== null || form.seriesName.trim() !== '';
}

// What the preview needs, or null while the series or the range is still empty.
export function toPreviewRequest(form: SetForm): PreviewBookSetRequest | null {
  if (!hasSeries(form) || form.range.trim() === '') return null;
  return form.seriesId !== null
    ? { seriesId: form.seriesId, seriesName: null, range: form.range.trim() }
    : { seriesId: null, seriesName: form.seriesName.trim(), range: form.range.trim() };
}

function blankToNull(text: string): string | null {
  return text.trim() === '' ? null : text.trim();
}

// A whole number of 1 or more, or null for an empty or unusable box.
export function parseTotal(text: string): number | null {
  const trimmed = text.trim();
  return /^\d+$/.test(trimmed) && Number(trimmed) >= 1 ? Number(trimmed) : null;
}

export function totalError(form: SetForm): string | undefined {
  if (form.seriesId !== null || form.expectedCount.trim() === '') return undefined;
  return parseTotal(form.expectedCount) === null ? 'Use a whole number of 1 or more.' : undefined;
}

export function coverError(text: string): string | undefined {
  const trimmed = text.trim();
  return trimmed === '' || /^https:\/\/\S+$/i.test(trimmed) ? undefined : 'Use a web address starting with https://.';
}

export function toAddRequest(form: SetForm): AddBookSetRequest {
  const existing = form.seriesId !== null;
  return {
    seriesId: existing ? form.seriesId : null,
    seriesName: existing ? null : form.seriesName.trim(),
    seriesType: form.seriesType,
    expectedCount: existing ? null : parseTotal(form.expectedCount),
    contributors: form.contributors.map((c) => ({ name: c.name, role: c.role })),
    publisherName: blankToNull(form.publisher),
    format: form.format,
    condition: form.condition,
    coverUrl: blankToNull(form.coverUrl),
    category: form.category,
    range: form.range.trim(),
  };
}

// The count the confirm button names, or 0 while there is nothing to add.
export function addCount(preview: BookSetPreview | null): number {
  return preview ? Number(preview.count) : 0;
}

export function confirmLabel(count: number): string {
  return count === 1 ? 'Add 1 book' : `Add ${count} books`;
}

export function previewSummary(preview: BookSetPreview): string {
  const count = Number(preview.count);
  return count === 1 ? 'This adds 1 book.' : `This adds ${count} books.`;
}

// Volumes the series already holds, as the text of the "skipped" line.
export function skippedText(preview: BookSetPreview): string {
  const volumes = preview.existingVolumes.map(Number);
  if (volumes.length === 0) return '';
  return `Already in the series and skipped: ${volumes.join(', ')}.`;
}
