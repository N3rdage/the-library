import type { components } from '../api/schema';
import { emptyForm, type AddBookForm } from './addBookRules';

type Schemas = components['schemas'];
export type BookLookupResult = Schemas['BookLookupResult'];
export type BookSearchCandidate = Schemas['BookSearchCandidate'];

const defaultFormat = emptyForm().format;

function formatDate(date: string, precision: Schemas['DatePrecision'] | undefined): string {
  if (precision === 'Year') return date.slice(0, 4);
  if (precision === 'Month') return date.slice(0, 7);
  return date;
}

function present(fields: Partial<Record<keyof AddBookForm, string | null | undefined>>): Partial<AddBookForm> {
  return Object.fromEntries(Object.entries(fields).filter(([, value]) => value != null && value !== ''));
}

export function formFromLookup(result: BookLookupResult): Partial<AddBookForm> {
  return {
    ...present({
      title: result.title,
      subtitle: result.subtitle,
      author: result.author,
      isbn: result.isbn,
      publisher: result.publisher,
      datePrinted: result.datePrinted ? formatDate(result.datePrinted, result.datePrintedPrecision) : null,
    }),
    ...(result.format ? { format: result.format } : {}),
  };
}

// Only an edition candidate names one printing; a work candidate lists many
// publishers and a span of years, so it fills the title and author alone.
export function formFromCandidate(candidate: BookSearchCandidate): Partial<AddBookForm> {
  const fields = { title: candidate.title, subtitle: candidate.subtitle, author: candidate.author };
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

// The Blazor page's rule: a lookup fills blanks and never overwrites what was
// typed. The format counts as blank while it still has its default.
export function fillBlanks(form: AddBookForm, found: Partial<AddBookForm>): void {
  const target = form as Record<keyof AddBookForm, unknown>;
  for (const [key, value] of Object.entries(found) as [keyof AddBookForm, unknown][]) {
    const typed = form[key];
    const blank = key === 'format' ? form.format === defaultFormat : typeof typed === 'string' && typed.trim() === '';
    if (blank) target[key] = value;
  }
}

// The title and author fields double as the search terms, so picking a
// candidate says which book they meant: its title, subtitle and author replace
// what was typed. The printing's details still only fill blanks.
export function applyCandidate(form: AddBookForm, candidate: BookSearchCandidate): void {
  const { title, subtitle, author, ...printing } = formFromCandidate(candidate);
  Object.assign(form, present({ title, subtitle, author }));
  fillBlanks(form, printing);
}
