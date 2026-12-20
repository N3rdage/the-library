// Pure logic for the series reading page.
import type { components } from '../api/schema';
import { splitWords } from './bookDetailFormat';
import { sortBooks, type SeriesBook } from './seriesBooks';

type SeriesPageBook = components['schemas']['SeriesPageBook'];
type SeriesPage = components['schemas']['SeriesPage'];

export interface PageBook extends SeriesBook {
  subtitle: string | null;
  coverUrl: string | null;
  year: number | null;
  formats: string[];
  illustrators: string[];
}

export type SeriesRow = { kind: 'book'; book: PageBook } | { kind: 'gap'; order: number };

/** Normalises an API book row, whose int fields the generated types allow as number or string. */
export function toPageBook(row: SeriesPageBook): PageBook {
  return {
    id: Number(row.id),
    title: row.title,
    subtitle: row.subtitle,
    author: row.author,
    seriesOrder: row.seriesOrder === null ? null : Number(row.seriesOrder),
    seriesOrderDisplay: row.seriesOrderDisplay,
    coverUrl: row.coverUrl,
    year: row.year === null ? null : Number(row.year),
    formats: row.formats,
    illustrators: row.illustrators,
  };
}

/**
 * The books in series order (unnumbered last) with a gap row at each missing
 * number, placed before the first book whose order is higher or that has none.
 */
export function mergeRows(books: readonly PageBook[], missingOrders: readonly number[]): SeriesRow[] {
  const sorted = sortBooks(books) as PageBook[];
  const gaps = [...new Set(missingOrders)].sort((a, b) => a - b);
  const rows: SeriesRow[] = [];
  const queue = [...gaps];
  for (const book of sorted) {
    for (let next = queue[0]; next !== undefined && (book.seriesOrder === null || next < book.seriesOrder); next = queue[0]) {
      rows.push({ kind: 'gap', order: next });
      queue.shift();
    }
    rows.push({ kind: 'book', book });
  }
  for (const order of queue) rows.push({ kind: 'gap', order });
  return rows;
}

/** "N owned of M", or "N owned" when the expected count is unknown. */
export function ownedText(owned: number, expected: number | null): string {
  return expected === null ? `${owned} owned` : `${owned} owned of ${expected}`;
}

/** "1998-2004" with an en dash, or the one year when first and last agree; blank when neither is known. */
export function yearSpan(first: number | null, last: number | null): string {
  if (first === null && last === null) return '';
  if (first === null || last === null || first === last) return String(first ?? last);
  return `${first}–${last}`;
}

/** "Hardcover, Trade paperback" from the BookFormat names. */
export function formatsText(formats: readonly string[]): string {
  return formats.map((f) => splitWords(f).toLowerCase().replace(/^./, (c) => c.toUpperCase())).join(', ');
}

/** The second line of a book row: year then formats, whichever are known. */
export function metaText(book: PageBook): string {
  return [book.year === null ? '' : String(book.year), formatsText(book.formats)].filter((p) => p !== '').join(' · ');
}

/** "illustrated by A, B" for a book with illustrators; blank when it has none. */
export function illustratedByText(illustrators: readonly string[]): string {
  return illustrators.length === 0 ? '' : `illustrated by ${illustrators.join(', ')}`;
}

/** Splits a description on blank lines into paragraphs; single line breaks stay inside one. */
export function paragraphs(description: string | null): string[] {
  if (!description) return [];
  return description
    .split(/\r?\n\s*\r?\n/)
    .map((p) => p.trim())
    .filter((p) => p !== '');
}

export interface PageHeader {
  id: number;
  name: string;
  author: string | null;
  type: SeriesPage['type'];
  owned: string;
  missing: string;
  publisher: string | null;
  years: string;
  people: string[];
  description: string[];
}

export function toHeader(page: SeriesPage): PageHeader {
  const expected = page.expectedCount === null ? null : Number(page.expectedCount);
  const missing = page.missingOrders.map(Number);
  return {
    id: Number(page.id),
    name: page.name,
    author: page.author,
    type: page.type,
    owned: ownedText(Number(page.ownedCount), expected),
    missing: missing.map((n) => `#${n}`).join(', '),
    publisher: page.publisher && page.publisher.trim() !== '' ? page.publisher : null,
    years: yearSpan(page.firstYear === null ? null : Number(page.firstYear), page.lastYear === null ? null : Number(page.lastYear)),
    people: page.topPeople.map((p) => p.name),
    description: paragraphs(page.description),
  };
}
