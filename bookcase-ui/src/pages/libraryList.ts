import type { LocationQuery, LocationQueryRaw } from 'vue-router';

// The Library list's page size, as GetLibraryBooks.PageSize on the server.
const pageSize = 20;

export const categories = [
  { title: 'All', value: '' },
  { title: 'Fiction', value: 'Fiction' },
  { title: 'Non-Fiction', value: 'NonFiction' },
] as const;

export const statuses = [
  { title: 'All', value: '' },
  { title: 'Unread', value: 'Unread' },
  { title: 'Reading', value: 'Reading' },
  { title: 'Read', value: 'Read' },
  { title: 'Reference', value: 'Reference' },
] as const;

type Category = (typeof categories)[number]['value'];
type Status = (typeof statuses)[number]['value'];

// The URL's whole state, under the names the Blazor page uses. Genre and series
// are 0 for all and -1 for the "(no ...)" bucket; tag is 0 for all.
export type LibraryListState = {
  q: string;
  page: number;
  category: Category;
  genre: number;
  tag: number;
  series: number;
  status: Status;
  author: string;
  removed: boolean;
};

function firstValue(value: LocationQuery[string] | undefined): string {
  const single = Array.isArray(value) ? value[0] : value;
  return single ?? '';
}

function integerOr(value: LocationQuery[string] | undefined, allowed: (n: number) => boolean, fallback: number): number {
  const text = firstValue(value).trim();
  const n = Number(text);
  return text !== '' && Number.isInteger(n) && allowed(n) ? n : fallback;
}

// The listed value that matches, without regard to case, else the default "".
function oneOf<T extends { value: string }>(options: readonly T[], value: string): T['value'] {
  return options.find((option) => option.value.toLowerCase() === value.trim().toLowerCase())?.value ?? '';
}

// The URL's state. Anything missing or invalid is its default; a page that is
// not a positive whole number is page 1.
export function stateFromQuery(query: LocationQuery): LibraryListState {
  return {
    q: firstValue(query.q).trim(),
    page: integerOr(query.page, (n) => n > 0, 1),
    category: oneOf(categories, firstValue(query.category)),
    genre: integerOr(query.genre, (n) => n > 0 || n === -1, 0),
    tag: integerOr(query.tag, (n) => n > 0, 0),
    series: integerOr(query.series, (n) => n > 0 || n === -1, 0),
    status: oneOf(statuses, firstValue(query.status)),
    author: firstValue(query.author).trim(),
    removed: firstValue(query.removed).toLowerCase() === 'true',
  };
}

// The URL query for a state; the defaults are left out.
export function queryFromState(state: LibraryListState): LocationQueryRaw {
  const query: LocationQueryRaw = {};
  if (state.q) query.q = state.q;
  if (state.category) query.category = state.category;
  if (state.genre) query.genre = String(state.genre);
  if (state.tag) query.tag = String(state.tag);
  if (state.series) query.series = String(state.series);
  if (state.status) query.status = state.status;
  if (state.author) query.author = state.author;
  if (state.removed) query.removed = 'true';
  if (state.page > 1) query.page = String(state.page);
  return query;
}

// The parameters of GET /api/library/books: the filters as in the URL, and the page always.
export function booksRequest(state: LibraryListState) {
  const { category, genre, tag, series, status, author, removed } = state;
  return {
    ...(state.q ? { q: state.q } : {}),
    ...(category ? { category } : {}),
    ...(genre ? { genre } : {}),
    ...(tag ? { tag } : {}),
    ...(series ? { series } : {}),
    ...(status ? { status } : {}),
    ...(author ? { author } : {}),
    ...(removed ? { removed } : {}),
    page: state.page,
  };
}

// True when two states differ at most in their page.
export function sameFilters(a: LibraryListState, b: LibraryListState): boolean {
  return JSON.stringify({ ...a, page: 1 }) === JSON.stringify({ ...b, page: 1 });
}

type Option = { id: number | string; name: string; parentGenreId?: number | string | null };
type Item = { title: string; value: number };

// The genre dropdown: All, "(no genre)", then the genres in the order given (the
// server sends each parent before its children), a child indented under its parent.
export function genreItems(genres: readonly Option[]): Item[] {
  const indent = ' '.repeat(4);
  return [
    { title: 'All', value: 0 },
    { title: '(no genre)', value: -1 },
    ...genres.map((g) => ({ title: `${g.parentGenreId == null ? '' : indent}${g.name}`, value: Number(g.id) })),
  ];
}

// The tag or series dropdown: All, the "(no ...)" bucket if there is one, then each option.
export function optionItems(options: readonly Option[], none?: string): Item[] {
  return [
    { title: 'All', value: 0 },
    ...(none ? [{ title: none, value: -1 }] : []),
    ...options.map((o) => ({ title: o.name, value: Number(o.id) })),
  ];
}

// "3 works" for a book of several; a book of one work shows nothing.
export function worksLine(workCount: number | string): string {
  const count = Number(workCount);
  return count > 1 ? `${count} works` : '';
}

// The line under a title: the subtitle if there is one, else the works count.
export function subtitleLine(subtitle: string | null | undefined, workCount: number | string): string {
  return subtitle?.trim() ? subtitle : worksLine(workCount);
}

// "Showing 21–40 of 53 books", as the Blazor Library page.
export function showingLine(page: number, totalCount: number): string {
  const first = (page - 1) * pageSize + 1;
  const last = Math.min(page * pageSize, totalCount);
  return `Showing ${first}–${last} of ${totalCount} books`;
}
