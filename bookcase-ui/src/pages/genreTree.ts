import type { components } from '../api/schema';

export type GenreItem = components['schemas']['GenreListItem'];

export interface GenreRow {
  genre: GenreItem;
  depth: number;
}

const byName = (a: GenreItem, b: GenreItem) => a.name.localeCompare(b.name, undefined, { sensitivity: 'accent' });
const parentOf = (genre: GenreItem) => (genre.parentGenreId === null ? null : Number(genre.parentGenreId));

// Top-level genres by name, each followed by its sub-genres (by name), with how deep each sits.
export function buildTree(genres: readonly GenreItem[]): GenreRow[] {
  const rows: GenreRow[] = [];
  const add = (genre: GenreItem, depth: number) => {
    rows.push({ genre, depth });
    genres.filter((g) => parentOf(g) === Number(genre.id)).sort(byName).forEach((child) => add(child, depth + 1));
  };
  genres.filter((g) => parentOf(g) === null).sort(byName).forEach((top) => add(top, 0));
  return rows;
}

// The genres a merge of `sourceId` may go into: all but itself and its sub-genres.
export function mergeTargets(genres: readonly GenreItem[], sourceId: number): GenreItem[] {
  const excluded = new Set([sourceId]);
  const pending = [sourceId];
  while (pending.length) {
    const parent = pending.pop();
    for (const genre of genres) {
      if (parentOf(genre) === parent && !excluded.has(Number(genre.id))) {
        excluded.add(Number(genre.id));
        pending.push(Number(genre.id));
      }
    }
  }
  return genres.filter((g) => !excluded.has(Number(g.id)));
}

// "Top level" first, then every genre with its name prefixed by a dash per level of depth.
export function parentOptions(rows: readonly GenreRow[]): { title: string; value: number | null }[] {
  return [
    { title: 'Top level', value: null },
    ...rows.map((row) => ({ title: '-'.repeat(row.depth) + row.genre.name, value: Number(row.genre.id) })),
  ];
}

export function workCountText(count: number | string): string {
  return `${count} work${Number(count) === 1 ? '' : 's'}`;
}

// What a merge moves, as Blazor words it: the works, and the sub-genres when there are any.
export function moveSummary(genre: GenreItem): string {
  const works = workCountText(genre.workCount);
  const children = Number(genre.childCount);
  return children === 0 ? works : `${works} and ${children} sub-genre${children === 1 ? '' : 's'}`;
}
