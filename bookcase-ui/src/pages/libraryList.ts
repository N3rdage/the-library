import type { LocationQuery, LocationQueryRaw } from 'vue-router';

// The Library list's page size, as GetLibraryBooks.PageSize on the server.
const pageSize = 20;

export type LibraryListState = { q: string; page: number };

function firstValue(value: LocationQuery[string] | undefined): string {
  const single = Array.isArray(value) ? value[0] : value;
  return single ?? '';
}

// The URL's q and page. A missing, non-numeric or non-positive page is page 1.
export function stateFromQuery(query: LocationQuery): LibraryListState {
  const page = Number(firstValue(query.page));
  return { q: firstValue(query.q).trim(), page: Number.isInteger(page) && page > 0 ? page : 1 };
}

// The URL query for a state; the defaults (no search, page 1) are left out.
export function queryFromState(state: LibraryListState): LocationQueryRaw {
  const query: LocationQueryRaw = {};
  if (state.q) query.q = state.q;
  if (state.page > 1) query.page = String(state.page);
  return query;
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
