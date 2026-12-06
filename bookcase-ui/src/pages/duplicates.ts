import type { components } from '../api/schema';
import { formatDay, splitWords } from './bookDetailFormat';

type Schemas = components['schemas'];
export type DuplicateReport = Schemas['DuplicateReport'];
export type DuplicateBookEdition = Schemas['DuplicateBookEdition'];

export type DuplicateBookSide = Schemas['DuplicateBookView'];
export type BookPairOutcome = Schemas['BookPairOutcome'];
export type BookPairOutcomeDescription = Schemas['BookPairOutcomeDescription'];

// What a resolved (or refused) book pair leaves for the page to show.
export interface BookPairResult {
  message: string;
  error: string;
  changed: boolean;
}

export const bookPairOutcomes: readonly { outcome: BookPairOutcome; label: string; color: string }[] = [
  { outcome: 'CapturedTwice', label: 'Captured twice by mistake', color: 'error' },
  { outcome: 'SameBookTwoCopies', label: 'Same book, two copies', color: 'primary' },
  { outcome: 'DifferentEditions', label: 'Different editions', color: 'primary' },
  { outcome: 'NotSameBook', label: 'Not the same book', color: 'secondary' },
];

// The API's line for an outcome and survivor; NotSameBook keeps both, so the lower book's line is used.
export function describeOutcome(
  descriptions: readonly BookPairOutcomeDescription[],
  outcome: BookPairOutcome,
  survivorId: number,
  lowerId: number,
): string {
  const forOutcome = descriptions.filter((d) => d.outcome === outcome);
  const wanted = outcome === 'NotSameBook' ? lowerId : survivorId;
  return (forOutcome.find((d) => Number(d.survivorId) === wanted) ?? forOutcome[0])?.description ?? '';
}

export type DuplicateTab = 'authors' | 'works' | 'books' | 'editions';

export interface TabSpec {
  key: DuplicateTab;
  label: string;
  // The entity name, singular, as the API's dismissal type.
  type: 'Author' | 'Work' | 'Book' | 'Edition';
  empty: string;
  dismissedLabel: string;
}

export const tabs: readonly TabSpec[] = [
  { key: 'authors', label: 'Authors', type: 'Author', empty: 'No duplicate authors detected.', dismissedLabel: 'dismissed authors' },
  { key: 'works', label: 'Works', type: 'Work', empty: 'No duplicate works detected.', dismissedLabel: 'dismissed works' },
  { key: 'books', label: 'Books', type: 'Book', empty: 'No duplicate books detected.', dismissedLabel: 'dismissed books' },
  { key: 'editions', label: 'Editions', type: 'Edition', empty: 'No duplicate editions detected.', dismissedLabel: 'dismissed editions' },
];

export const dismissedMessage = 'Pair dismissed — you can un-ignore it from the Dismissed section.';
export const unignoredMessage = 'Pair un-ignored — back in the active list.';

export type DuplicateSideView =
  | Schemas['DuplicateAuthorView']
  | Schemas['DuplicateWorkView']
  | Schemas['DuplicateBookView']
  | Schemas['DuplicateEditionView'];

// A pair of any of the four kinds.
export interface DuplicatePair {
  lower: DuplicateSideView;
  higher: DuplicateSideView;
  matchReason: string;
  dismissed: Schemas['DismissalInfo'] | null;
}

export function activePairs(pairs: readonly DuplicatePair[]): DuplicatePair[] {
  return pairs.filter((pair) => !pair.dismissed);
}

export function dismissedPairs(pairs: readonly DuplicatePair[]): DuplicatePair[] {
  return pairs.filter((pair) => pair.dismissed);
}

// "Hide dismissed authors (2)" or "Show dismissed authors (2)".
export function dismissedToggleLabel(spec: TabSpec, shown: boolean, count: number): string {
  return `${shown ? 'Hide' : 'Show'} ${spec.dismissedLabel} (${count})`;
}

export function plural(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}

// "Mar 2020" for a month, "2020" for a year, else "1 Mar 2020": PartialDateParser.Format.
export function formatPartialDate(date: string, precision: Schemas['DatePrecision'] | undefined): string {
  const day = formatDay(date);
  if (precision === 'Year') return day.slice(-4);
  if (precision === 'Month') return day.slice(day.indexOf(' ') + 1);
  return day;
}

// "Hardcover · edition 2", or the format alone.
export function editionTitle(edition: DuplicateBookEdition): string {
  const format = splitWords(edition.format);
  return edition.editionNumber === null ? format : `${format} · edition ${edition.editionNumber}`;
}

// "Penguin · Mar 2020 · ISBN 978...", the publisher and ISBN falling back as Blazor does.
export function editionDetail(edition: DuplicateBookEdition): string {
  const parts = [edition.publisherName ?? 'unknown publisher'];
  if (edition.datePrinted) parts.push(formatPartialDate(edition.datePrinted, edition.datePrintedPrecision));
  parts.push(edition.isbn?.trim() ? `ISBN ${edition.isbn}` : 'no ISBN');
  return parts.join(' · ');
}

// "2 owned copies: signed, loose". The server sends one label per copy, null when unlabelled.
export function copyText(edition: { copyLabels: readonly (string | null)[] }): string {
  const text = `${plural(edition.copyLabels.length, 'owned copy', 'owned copies')}`;
  const labels = edition.copyLabels.filter((label): label is string => !!label?.trim());
  return labels.length ? `${text}: ${labels.join(', ')}` : text;
}
