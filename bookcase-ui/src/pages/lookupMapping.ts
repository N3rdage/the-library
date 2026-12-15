import type { components } from '../api/schema';
import { emptyForm, type AddBookForm } from './addBookRules';

type Schemas = components['schemas'];
export type BookLookupResult = Schemas['BookLookupResult'];
export type BookSearchCandidate = Schemas['BookSearchCandidate'];

const defaultFormat = emptyForm().format;

export function formatDate(date: string, precision: Schemas['DatePrecision'] | undefined): string {
  if (precision === 'Year') return date.slice(0, 4);
  if (precision === 'Month') return date.slice(0, 7);
  return date;
}

function present(fields: Partial<Record<keyof AddBookForm, string | string[] | null | undefined>>): Partial<AddBookForm> {
  return Object.fromEntries(Object.entries(fields).filter(([, value]) => value != null && value.length > 0));
}

export function formFromLookup(result: BookLookupResult): Partial<AddBookForm> {
  return {
    ...present({
      title: result.title,
      subtitle: result.subtitle,
      authors: result.author ? [result.author] : null,
      isbn: result.isbn,
      publisher: result.publisher,
      datePrinted: result.datePrinted ? formatDate(result.datePrinted, result.datePrintedPrecision) : null,
      coverUrl: result.coverUrl,
      synopsis: result.description,
      foundSynopsis: result.description,
    }),
    ...(result.description ? { foundSynopsisSource: result.descriptionSource ?? 'None' } : {}),
    ...(result.format ? { format: result.format } : {}),
  };
}

// Only an edition candidate names one printing; a work candidate lists many
// publishers and a span of years, so it fills the title and author alone.
export function formFromCandidate(candidate: BookSearchCandidate): Partial<AddBookForm> {
  const fields = {
    title: candidate.title,
    subtitle: candidate.subtitle,
    authors: candidate.author ? [candidate.author] : null,
    coverUrl: candidate.coverUrl,
    firstPublished: candidate.firstPublishYear == null ? null : String(candidate.firstPublishYear),
  };
  if (!candidate.isEdition) return present(fields);
  const sameYear = candidate.earliestEditionYear === candidate.latestEditionYear ? candidate.earliestEditionYear : null;
  return {
    ...present({
      ...fields,
      isbn: candidate.isbn,
      publisher: candidate.publishers?.[0],
      datePrinted: sameYear == null ? null : String(sameYear),
      editionNumber: candidate.editionNumber == null ? null : String(candidate.editionNumber),
    }),
    ...(candidate.normalizedFormat ? { format: candidate.normalizedFormat } : {}),
  };
}

// What describes a work, not a collection of them.
const workOnly: (keyof AddBookForm)[] = ['synopsis', 'foundSynopsis', 'foundSynopsisSource', 'firstPublished'];

// The Blazor page's rule: a lookup fills blanks and never overwrites what was
// typed. The format counts as blank while it still has its default, and the
// found synopsis and its source follow the synopsis text.
export function fillBlanks(form: AddBookForm, found: Partial<AddBookForm>): void {
  const target = form as Record<keyof AddBookForm, unknown>;
  const synopsisBlank = form.synopsis.trim() === '';
  for (const [key, value] of Object.entries(found) as [keyof AddBookForm, unknown][]) {
    if (form.isCollection && workOnly.includes(key)) continue;
    const typed = form[key];
    let blank = key === 'format' ? form.format === defaultFormat : typeof typed === 'string' && typed.trim() === '';
    if (Array.isArray(typed)) blank = typed.length === 0;
    if (key === 'foundSynopsis' || key === 'foundSynopsisSource') blank = synopsisBlank;
    if (blank) target[key] = value;
  }
}

// The title and author fields double as the search terms, so picking a
// candidate says which book they meant: its title, subtitle and author replace
// what was typed. The printing's details still only fill blanks.
export function applyCandidate(form: AddBookForm, candidate: BookSearchCandidate): void {
  const { title, subtitle, authors, ...printing } = formFromCandidate(candidate);
  // A collection's works carry the subtitle and the authors; its rows stay as they are.
  Object.assign(form, present(form.isCollection ? { title } : { title, subtitle, authors }));
  fillBlanks(form, printing);
}

// Which catalogues a search asked, by whether they answered.
export interface CatalogueStatus {
  answered: string[];
  failed: string[];
}

export function allCataloguesFailed(status: CatalogueStatus | null): boolean {
  return status !== null && status.answered.length === 0 && status.failed.length > 0;
}

// Said above a list that is missing some catalogues' share; null when none is missing.
export function missingCataloguesNote(status: CatalogueStatus | null): string | null {
  if (status === null || status.answered.length === 0 || status.failed.length === 0) return null;
  const names =
    status.failed.length === 1 ? status.failed[0] : `${status.failed.slice(0, -1).join(', ')} and ${status.failed.at(-1)}`;
  return `${names} didn't answer, so this list may be missing some books.`;
}
