import type { LocationQuery, LocationQueryRaw } from 'vue-router';
import type { components } from '../api/schema';
import { formatDay, splitWords } from './bookDetailFormat';
import { plural, type DuplicateTab } from './duplicates';

type Schemas = components['schemas'];
export type AuthorMergeLoad = Schemas['AuthorMergeLoadResult'];
export type WorkMergeLoad = Schemas['WorkMergeLoadResult'];
export type EditionMergeLoad = Schemas['EditionMergeLoadResult'];
type AuthorDetail = Schemas['AuthorMergeDetail'];
type WorkDetail = Schemas['WorkMergeDetail'];
type EditionDetail = Schemas['EditionMergeDetail'];

export type MergeKind = 'author' | 'work' | 'edition';

export const kindTitles: Record<MergeKind, string> = {
  author: 'Merge authors',
  work: 'Merge works',
  edition: 'Merge editions',
};

export const kindIntros: Record<MergeKind, string> = {
  author:
    'Pick a winner. The other author will be deleted, and its works and aliases will be reassigned to the winner. '
    + 'This cannot be undone — if you need to keep any fields from the loser (notes, specific spellings), '
    + 'copy them into the winner on the Authors page first.',
  work:
    'Pick a winner. The other Work will be deleted, and any Books containing the loser will be reassigned to the winner. '
    + 'Empty fields on the winner (subtitle, first-published year, synopsis) will be auto-filled from the loser; '
    + 'genres will be unioned. Anything the winner already has stays. The preview below lists exactly what will be copied across.',
  edition:
    'Pick a winner. All copies on the loser will be reassigned to the winner, and the loser will be deleted. '
    + 'Empty fields on the winner (ISBN, date printed, publisher, cover) will be auto-filled from the loser; '
    + 'fields the winner already has stay. Both editions must belong to the same Book — '
    + 'if the Books themselves are duplicates, merge the Books first.',
};

export const missingMessages: Record<MergeKind, string> = {
  author: 'One or both Authors could not be loaded — they may have been merged or deleted already.',
  work: 'One or both Works could not be loaded — they may have been merged or deleted already.',
  edition: 'One or both Editions could not be loaded — they may have been merged or deleted already.',
};

// One side of the pair, ready to show.
export interface MergeCard {
  id: number;
  radio: string;
  coverUrl: string | null;
  coverAlt: string;
  badge: { text: string; alias: boolean } | null;
  book: { id: number; title: string } | null;
  lines: string[];
  sample: { label: string; titles: string[]; more: number } | null;
}

export interface MergeSummary {
  winner: string;
  text: string;
  hints: string[];
}

export interface MergePreview {
  cards: [MergeCard, MergeCard];
  // The reason the pair cannot merge, else null.
  incompatibility: string | null;
  headsUp: string | null;
  summary: (winnerId: number) => MergeSummary;
}

const num = (value: number | string): number => Number(value);

function sample(label: string, titles: string[], total: number): MergeCard['sample'] {
  return titles.length ? { label, titles, more: Math.max(0, total - titles.length) } : null;
}

function pick<T extends { id: number | string }>(pair: [T, T], winnerId: number): [T, T] {
  return num(pair[0].id) === winnerId ? pair : [pair[1], pair[0]];
}

function authorCard(d: AuthorDetail): MergeCard {
  const works = num(d.workCount);
  return {
    id: num(d.id),
    radio: `Make ${d.name} the winner`,
    coverUrl: d.coverArtUrl,
    coverAlt: d.name,
    badge: d.canonicalAuthorId === null
      ? { text: 'canonical', alias: false }
      : { text: `alias of ${d.canonicalName}`, alias: true },
    book: null,
    lines: [`id ${num(d.id)}`, `${plural(works, 'work', 'works')} · ${plural(num(d.aliasCount), 'alias', 'aliases')}`],
    sample: sample('Sample works:', d.sampleWorkTitles, works),
  };
}

function workCard(d: WorkDetail): MergeCard {
  const books = num(d.bookCount);
  const lines = [];
  if (d.subtitle?.trim()) lines.push(d.subtitle);
  lines.push(`by ${d.authorName}`);
  const facts = d.firstPublishedYear === null ? [] : [`first pub. ${num(d.firstPublishedYear)}`];
  lines.push([...facts, plural(books, 'book', 'books'), `id ${num(d.id)}`].join(' · '));
  if (d.genreNames.length) lines.push(`Genres: ${d.genreNames.join(', ')}`);
  return {
    id: num(d.id),
    radio: `Make "${d.title}" the winner`,
    coverUrl: d.coverArtUrl,
    coverAlt: d.title,
    badge: null,
    book: null,
    lines,
    sample: sample('Sample books:', d.sampleBookTitles, books),
  };
}

function editionCard(d: EditionDetail): MergeCard {
  const isbn = d.isbn?.trim() ? `ISBN ${d.isbn}` : 'no ISBN';
  const printed = d.datePrinted ? [`printed ${formatDay(d.datePrinted)}`] : [];
  return {
    id: num(d.id),
    radio: 'Make this the winner',
    coverUrl: d.coverArtUrl,
    coverAlt: 'Edition cover',
    badge: null,
    book: { id: num(d.bookId), title: d.bookTitle },
    lines: [
      `${splitWords(d.format)} · ${isbn}`,
      [d.publisherName ?? 'unknown publisher', ...printed, plural(num(d.copyCount), 'copy', 'copies'), `id ${num(d.id)}`].join(' · '),
    ],
    sample: null,
  };
}

// What the merge fills in from the loser, as WorkMergeViewModel and EditionMergeViewModel list it.
export function workHints(winner: WorkDetail, loser: WorkDetail): string[] {
  const hints: string[] = [];
  if (!winner.subtitle?.trim() && loser.subtitle?.trim()) hints.push(`Subtitle "${loser.subtitle}"`);
  if (!winner.hasSynopsis && loser.hasSynopsis) hints.push('Synopsis');
  if (winner.firstPublishedYear === null && loser.firstPublishedYear !== null) {
    hints.push(`First-published year ${num(loser.firstPublishedYear)}`);
  }
  const have = new Set(winner.genreNames.map((g) => g.toLowerCase()));
  const added = loser.genreNames.filter((g) => !have.has(g.toLowerCase()));
  if (added.length) hints.push(`${plural(added.length, 'genre', 'genres')}: ${added.join(', ')}`);
  return hints;
}

export function editionHints(winner: EditionDetail, loser: EditionDetail): string[] {
  const hints: string[] = [];
  if (!winner.datePrinted && loser.datePrinted) hints.push(`Date printed ${formatDay(loser.datePrinted)}`);
  if (!winner.coverArtUrl?.trim() && loser.coverArtUrl?.trim()) hints.push('Cover image');
  if (!winner.publisherName && loser.publisherName) hints.push(`Publisher "${loser.publisherName}"`);
  if (!winner.isbn?.trim() && loser.isbn?.trim()) hints.push(`ISBN ${loser.isbn}`);
  return hints;
}

// Null when either side is gone.
export function authorPreview(load: AuthorMergeLoad): MergePreview | null {
  if (!load.lower || !load.higher) return null;
  const sides: [AuthorDetail, AuthorDetail] = [load.lower, load.higher];
  return {
    cards: [authorCard(sides[0]), authorCard(sides[1])],
    incompatibility: load.incompatibilityReason,
    headsUp: null,
    summary: (winnerId) => {
      const [winner, loser] = pick(sides, winnerId);
      return {
        winner: winner.name,
        text: `Will reassign ${plural(num(loser.workCount), 'work', 'works')} and ${plural(num(loser.aliasCount), 'alias', 'aliases')} `
          + `from "${loser.name}" to the winner, then delete "${loser.name}".`,
        hints: [],
      };
    },
  };
}

export function workPreview(load: WorkMergeLoad): MergePreview | null {
  if (!load.lower || !load.higher) return null;
  const sides: [WorkDetail, WorkDetail] = [load.lower, load.higher];
  const shared = num(load.sharedBookCount);
  return {
    cards: [workCard(sides[0]), workCard(sides[1])],
    incompatibility: load.incompatibilityReason,
    headsUp: shared > 0
      ? `Heads up: ${plural(shared, 'book', 'books')} currently ${shared === 1 ? 'contains' : 'contain'} both of these Works. `
        + 'Post-merge each of those Books will contain only the winner — the loser-side attachment is dropped. '
        + "That's usually what you want (the compendium thought it had two separate stories, but they were the same Work), "
        + 'but it does reduce the Works-count on those Books by one.'
      : null,
    summary: (winnerId) => {
      const [winner, loser] = pick(sides, winnerId);
      const books = num(loser.bookCount);
      const attached = Math.max(0, books - shared);
      const parts = [`Will delete "${loser.title}" (${plural(books, 'book', 'books')}).`];
      if (attached > 0) parts.push(`${plural(attached, 'book', 'books')} that only contained the loser will be attached to the winner.`);
      if (shared > 0) parts.push(`${plural(shared, 'book', 'books')} that already contain the winner will simply lose the loser attachment.`);
      return { winner: winner.title, text: parts.join(' '), hints: workHints(winner, loser) };
    },
  };
}

export function editionPreview(load: EditionMergeLoad): MergePreview | null {
  if (!load.lower || !load.higher) return null;
  const sides: [EditionDetail, EditionDetail] = [load.lower, load.higher];
  return {
    cards: [editionCard(sides[0]), editionCard(sides[1])],
    incompatibility: load.incompatibilityReason,
    headsUp: null,
    summary: (winnerId) => {
      const [winner, loser] = pick(sides, winnerId);
      return {
        winner: winner.isbn?.trim() ? `${splitWords(winner.format)} · ISBN ${winner.isbn}` : splitWords(winner.format),
        text: `Will delete the loser and reassign ${plural(num(loser.copyCount), 'copy', 'copies')} from it to the winner.`,
        hints: editionHints(winner, loser),
      };
    },
  };
}

// The merge result as the query /duplicates reads back, named as the classic page names it.
export function authorQuery(r: Schemas['AuthorMergeResult']): LocationQueryRaw {
  return {
    mergedAuthorWinner: r.winnerName ?? 'winner',
    mergedAuthorLoser: r.loserName ?? 'loser',
    worksReassigned: String(num(r.worksReassigned)),
    aliasesReassigned: String(num(r.aliasesReassigned)),
    promoted: r.winnerPromotedToCanonical ? '1' : '0',
  };
}

export function workQuery(r: Schemas['WorkMergeResult']): LocationQueryRaw {
  return {
    mergedWorkWinner: r.winnerTitle ?? 'winner',
    mergedWorkLoser: r.loserTitle ?? 'loser',
    booksReassigned: String(num(r.booksReassigned)),
    booksAlreadyShared: String(num(r.booksAlreadyShared)),
    fieldsAutoFilled: String(num(r.fieldsAutoFilled)),
  };
}

export function editionQuery(r: Schemas['EditionMergeResult']): LocationQueryRaw {
  return {
    mergedEditionWinner: r.winnerLabel ?? 'winner',
    mergedEditionLoser: r.loserLabel ?? 'loser',
    copiesReassigned: String(num(r.copiesReassigned)),
    editionFieldsAutoFilled: String(num(r.fieldsAutoFilled)),
  };
}

function count(query: LocationQuery, name: string): number {
  const value = Number(query[name]);
  return Number.isFinite(value) ? value : 0;
}

function text(query: LocationQuery, name: string): string {
  const value = query[name];
  return typeof value === 'string' ? value : '';
}

// The tab and success line a merge redirect asks /duplicates for, worded as Index.razor words them.
export function mergeNotice(query: LocationQuery): { tab: DuplicateTab; message: string } | null {
  const autoFilled = (n: number) => (n > 0 ? `, ${plural(n, 'field', 'fields')} auto-filled from loser` : '');
  const author = [text(query, 'mergedAuthorWinner'), text(query, 'mergedAuthorLoser')] as const;
  if (author[0] && author[1]) {
    const promoted = text(query, 'promoted') === '1' ? ` "${author[0]}" was promoted to canonical.` : '';
    return {
      tab: 'authors',
      message: `Merged "${author[1]}" into "${author[0]}" — ${plural(count(query, 'worksReassigned'), 'work', 'works')}, `
        + `${plural(count(query, 'aliasesReassigned'), 'alias', 'aliases')} reassigned.${promoted}`,
    };
  }
  const work = [text(query, 'mergedWorkWinner'), text(query, 'mergedWorkLoser')] as const;
  if (work[0] && work[1]) {
    const shared = count(query, 'booksAlreadyShared');
    const both = shared > 0 ? `, ${shared} already contained both (winner kept, loser dropped)` : '';
    return {
      tab: 'works',
      message: `Merged "${work[1]}" into "${work[0]}" — ${plural(count(query, 'booksReassigned'), 'book', 'books')} reassigned`
        + `${both}${autoFilled(count(query, 'fieldsAutoFilled'))}.`,
    };
  }
  const edition = [text(query, 'mergedEditionWinner'), text(query, 'mergedEditionLoser')] as const;
  if (edition[0] && edition[1]) {
    return {
      tab: 'editions',
      message: `Merged "${edition[1]}" into "${edition[0]}" — ${plural(count(query, 'copiesReassigned'), 'copy', 'copies')} reassigned`
        + `${autoFilled(count(query, 'editionFieldsAutoFilled'))}.`,
    };
  }
  return null;
}
