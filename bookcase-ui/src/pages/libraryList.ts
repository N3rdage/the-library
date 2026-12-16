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

export const groupings = [
  { title: 'Author', value: 'Author' },
  { title: 'Genre', value: 'Genre' },
  { title: 'None (flat list)', value: 'None' },
] as const;

type Category = (typeof categories)[number]['value'];
type Grouping = (typeof groupings)[number]['value'];
type Status = (typeof statuses)[number]['value'];

// The URL's whole state, under the names the Blazor page uses. Genre and series
// are 0 for all and -1 for the "(no ...)" bucket; tag is 0 for all.
export type LibraryListState = {
  q: string;
  group: Grouping;
  page: number;
  category: Category;
  genre: number;
  tag: number;
  series: number;
  status: Status;
  author: string;
  removed: boolean;
  // Only the books whose works do not share a lead author, the "Various authors" group.
  various: boolean;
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

// The listed value that matches, without regard to case, else `fallback`.
function oneOf<T extends { value: string }>(options: readonly T[], value: string, fallback: T['value'] = ''): T['value'] {
  return options.find((option) => option.value.toLowerCase() === value.trim().toLowerCase())?.value ?? fallback;
}

// The URL's state. Anything missing or invalid is its default; a page that is
// not a positive whole number is page 1.
export function stateFromQuery(query: LocationQuery): LibraryListState {
  return {
    q: firstValue(query.q).trim(),
    group: oneOf(groupings, firstValue(query.group), 'Author'),
    page: integerOr(query.page, (n) => n > 0, 1),
    category: oneOf(categories, firstValue(query.category)),
    genre: integerOr(query.genre, (n) => n > 0 || n === -1, 0),
    tag: integerOr(query.tag, (n) => n > 0, 0),
    series: integerOr(query.series, (n) => n > 0 || n === -1, 0),
    status: oneOf(statuses, firstValue(query.status)),
    author: firstValue(query.author).trim(),
    removed: firstValue(query.removed).toLowerCase() === 'true',
    various: firstValue(query.various).toLowerCase() === 'true',
  };
}

// The URL query for a state; the defaults are left out.
export function queryFromState(state: LibraryListState): LocationQueryRaw {
  const query: LocationQueryRaw = {};
  if (state.q) query.q = state.q;
  if (state.group !== 'Author') query.group = state.group;
  if (state.category) query.category = state.category;
  if (state.genre) query.genre = String(state.genre);
  if (state.tag) query.tag = String(state.tag);
  if (state.series) query.series = String(state.series);
  if (state.status) query.status = state.status;
  if (state.author) query.author = state.author;
  if (state.removed) query.removed = 'true';
  if (state.various) query.various = 'true';
  if (state.page > 1) query.page = String(state.page);
  return query;
}

function filtersRequest(state: LibraryListState) {
  const { category, genre, tag, series, status, author, removed, various } = state;
  return {
    ...(state.q ? { q: state.q } : {}),
    ...(category ? { category } : {}),
    ...(genre ? { genre } : {}),
    ...(tag ? { tag } : {}),
    ...(series ? { series } : {}),
    ...(status ? { status } : {}),
    ...(author ? { author } : {}),
    ...(removed ? { removed } : {}),
    ...(various ? { various } : {}),
  };
}

// The parameters of GET /api/library/books: the filters as in the URL, and the page always.
export function booksRequest(state: LibraryListState) {
  return { ...filtersRequest(state), page: state.page };
}

// The parameters of GET /api/library/groups: the filters as in the URL, and the grouping.
export function groupsRequest(state: LibraryListState) {
  return { ...filtersRequest(state), group: state.group };
}

// True when every field of the two states is equal.
export function sameState(a: LibraryListState, b: LibraryListState): boolean {
  return (Object.keys(a) as (keyof LibraryListState)[]).every((key) => a[key] === b[key]);
}

// True when two states differ at most in their page.
export function sameFilters(a: LibraryListState, b: LibraryListState): boolean {
  return sameState({ ...a, page: 1 }, { ...b, page: 1 });
}

// Whether the page shows group rows. A specific series always shows its books in
// reading order, whatever the grouping, as the Blazor page does.
export function isGrouped(state: LibraryListState): boolean {
  return state.group !== 'None' && state.series <= 0;
}

// The keys of the "(no genre)" and "Various authors" groups, as GroupRow.NoneKey
// and GroupRow.VariousKey on the server.
const noneKey = '_none';
const variousKey = '_various';

// The URL query that drills a group row into the flat list: the current filters
// carried over, back at page 1, with the row's author or genre pinned.
export function drillQuery(state: LibraryListState, row: { key: string; label: string }): LocationQueryRaw {
  const flat: LibraryListState = { ...state, group: 'None', page: 1 };
  switch (state.group) {
    case 'Author':
      // "Various authors" has no author to filter by, so it pins the lead-author rule.
      return row.key === variousKey
        ? queryFromState({ ...flat, author: '', various: true })
        : queryFromState({ ...flat, author: row.label });
    case 'Genre':
      return queryFromState({ ...flat, genre: row.key === noneKey ? -1 : Number(row.key) });
    default:
      throw new Error(`No group drill for the grouping ${state.group}.`);
  }
}

// "1 book" / "3 books", as the Blazor group rows.
export function bookCountLabel(count: number | string): string {
  const n = Number(count);
  return `${n} book${n === 1 ? '' : 's'}`;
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
