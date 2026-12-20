import type { components } from '../api/schema';

type SeriesType = components['schemas']['SeriesType'];
type SaveSeriesRequest = components['schemas']['SaveSeriesRequest'];

export const nameMaxLength = 300;
export const authorMaxLength = 200;
// The same limit as a work's synopsis; the server refuses a longer description.
export const descriptionMaxLength = 4000;

export interface SeriesForm {
  name: string;
  author: string;
  type: SeriesType;
  expectedCount: string;
  description: string;
}

export const typeItems: { title: string; value: SeriesType }[] = [
  { title: 'Series', value: 'Series' },
  { title: 'Collection', value: 'Collection' },
];

// Only a numbered series has an expected size; a collection is a loose grouping.
export function showsExpectedCount(type: SeriesType): boolean {
  return type === 'Series';
}

function blankToNull(text: string): string | null {
  return text.trim() === '' ? null : text.trim();
}

// A whole number, or null when the box is empty or holds something else.
export function parseExpectedCount(text: string): number | null {
  const trimmed = text.trim();
  return /^\d+$/.test(trimmed) ? Number(trimmed) : null;
}

export function toRequest(form: SeriesForm): SaveSeriesRequest {
  return {
    name: form.name.trim(),
    author: blankToNull(form.author),
    type: form.type,
    expectedCount: showsExpectedCount(form.type) ? parseExpectedCount(form.expectedCount) : null,
    description: blankToNull(form.description),
  };
}

export function nameError(name: string): string | undefined {
  return name.trim().length > nameMaxLength ? `At most ${nameMaxLength} characters.` : undefined;
}

export function authorError(author: string): string | undefined {
  return author.trim().length > authorMaxLength ? `At most ${authorMaxLength} characters.` : undefined;
}

export function descriptionError(description: string): string | undefined {
  return description.trim().length > descriptionMaxLength ? `At most ${descriptionMaxLength} characters.` : undefined;
}

// Text that is not a whole number of at least 1 would otherwise be sent as no count at all.
export function expectedCountError(text: string): string | undefined {
  if (text.trim() === '') return undefined;
  const count = parseExpectedCount(text);
  return count === null || count < 1 ? 'Enter a whole number, 1 or more.' : undefined;
}
