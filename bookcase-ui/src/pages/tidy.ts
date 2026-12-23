import type { components } from '../api/schema';
import { roundHalfAwayFromZero } from './assistantUsage';

type Schemas = components['schemas'];
export type TidyProposalRow = Schemas['TidyProposalRow'];
export type TidyProposalKind = Schemas['TidyProposalKind'];
export type TidyProposalState = Schemas['TidyProposalState'];
export type TidyDecisionResult = Schemas['TidyDecisionResult'];

// TidyViewModel.KindLabel, in the enum's order.
export const kindLabels: Readonly<Record<TidyProposalKind, string>> = {
  BookGenres: 'Book genres',
  GenreMerge: 'Genre merge',
  GenreRename: 'Genre rename',
  MissingWorks: 'Missing works',
  Cover: 'Cover',
  WorkSynopsisLookup: 'Synopsis from the catalogues',
  WorkSynopsisTidy: 'Tidy catalogue synopses',
  WorkSynopsisSuggest: 'Suggest missing synopses',
  BookSynopsisSuggest: 'Suggest book synopses',
  AuthorGenreSpread: "Genre on all of an author's works",
};

export const kinds = Object.keys(kindLabels) as TidyProposalKind[];
export const states: readonly TidyProposalState[] = ['Waiting', 'Accepted', 'Rejected'];

export const kindItems: readonly { title: string; value: TidyProposalKind | null }[] = [
  { title: 'All kinds', value: null },
  ...kinds.map((kind) => ({ title: kindLabels[kind], value: kind })),
];

export const stateItems: readonly { title: string; value: TidyProposalState | null }[] = [
  { title: 'All states', value: null },
  ...states.map((state) => ({ title: state, value: state })),
];

export const emptyText = 'No suggestions match these filters.';
export const acceptFailure = 'The proposal could not be accepted.';
export const rejectFailure = 'The proposal could not be rejected.';
export const decideFailure = 'The proposal could not be decided.';

export interface TidyFilters {
  kind: TidyProposalKind | null;
  state: TidyProposalState | null;
}

export const defaultFilters: TidyFilters = { kind: null, state: 'Waiting' };

// The proposals query: a filter left on "All" is left out.
export function filterQuery(filters: TidyFilters): { kind?: string; state?: string } {
  return {
    ...(filters.kind ? { kind: filters.kind } : {}),
    ...(filters.state ? { state: filters.state } : {}),
  };
}

export function confidenceLabel(confidence: number | string): string {
  return `${confidence}%`;
}

export function waitingShown(rows: readonly TidyProposalRow[]): TidyProposalRow[] {
  return rows.filter((row) => row.state === 'Waiting');
}

// "Accept all shown" waits for any single decision in flight, and a single decision waits for it.
export function canAcceptAll(rows: readonly TidyProposalRow[], acceptingAll: boolean, decidingCount: number): boolean {
  return waitingShown(rows).length > 0 && !acceptingAll && decidingCount === 0;
}

const plural = (count: number) => (count === 1 ? '' : 's');

export function acceptAllTitle(count: number): string {
  return `Accept ${count} suggestion${plural(count)}?`;
}

export function acceptAllBody(count: number): string {
  return `The ${count} waiting suggestion${plural(count)} shown will be applied to your library. Any that cannot be applied stay waiting and show why.`;
}

export type TidyRunRow = Schemas['TidyRunRow'];
export type TidyRunsResponse = Schemas['TidyRunsResponse'];

export const noKindsText = 'No tidy-up kinds are available yet.';
export const limitCaption = 'The run stops at whichever limit comes first.';
export const minDollarLimit = 0.01;
export const dollarLimitHint = 'Optional. Leave blank to run to the book limit.';

// A blank field (v-model.number gives '') or a non-number means no dollar limit.
export function dollarLimitValue(value: unknown): number | null {
  if (value === '' || value === null || value === undefined) return null;
  const n = Number(value);
  return Number.isFinite(n) ? n : null;
}

export function runInProgress(runs: readonly TidyRunRow[]): boolean {
  return runs.some((run) => run.state === 'Running');
}

// TidyViewModel.SetStartKind: the limits of the kind's last run (the list is newest first), else the pilot's.
export function startLimits(
  kind: TidyProposalKind,
  info: Pick<TidyRunsResponse, 'runs' | 'pilotBookLimit' | 'firstDollarLimit'>,
): { dollarLimit: number | null; bookLimit: number } {
  const last = info.runs.find((run) => run.kind === kind);
  return {
    dollarLimit: last ? (last.dollarLimit === null ? null : Number(last.dollarLimit)) : Number(info.firstDollarLimit),
    bookLimit: Number(last?.bookLimit ?? info.pilotBookLimit),
  };
}

// "12 of 50 books".
export function booksLabel(run: TidyRunRow): string {
  return `${run.booksExamined} of ${run.bookLimit} books`;
}

// "$0.0042 of $1.00", or "$0.0042, no limit" for a run without a dollar limit: the spend to the hundredth of
// a cent, with a trailing zero past the cents dropped.
export function spendLabel(run: TidyRunRow): string {
  const fixed = Number(run.spentUsd).toFixed(4);
  const spent = fixed.endsWith('00') ? fixed.slice(0, -2) : fixed.endsWith('0') ? fixed.slice(0, -1) : fixed;
  return run.dollarLimit === null ? `$${spent}, no limit` : `$${spent} of $${Number(run.dollarLimit).toFixed(2)}`;
}

// TidyViewModel.UsageLabel: "1,234 in / 567 out tokens, about $0.42", with " (not priced: a, b)" after the
// cost when some models have no price, or ", not priced: a" instead of a cost when nothing priced was used.
export function usageLabel(run: TidyRunRow): string {
  const text = `${Number(run.inputTokens).toLocaleString('en-US')} in / ${Number(run.outputTokens).toLocaleString('en-US')} out tokens`;
  const unpriced = run.unpricedModels.join(', ');
  const spent = Number(run.spentUsd);
  if (unpriced && spent === 0) return `${text}, not priced: ${unpriced}`;
  const withCost = `${text}, about $${roundHalfAwayFromZero(spent).toFixed(2)}`;
  return unpriced ? `${withCost} (not priced: ${unpriced})` : withCost;
}

export type TidyProposalBook = Schemas['TidyProposalBook'];
export type TidyProposalBookWork = Schemas['TidyProposalBookWork'];

// Proposal id -> the book it is about; proposals about no book (the genre kinds) are not in the map.
export function bookByProposal(books: readonly TidyProposalBook[]): Map<number, TidyProposalBook> {
  const map = new Map<number, TidyProposalBook>();
  for (const book of books) {
    for (const id of book.proposalIds) map.set(Number(id), book);
  }
  return map;
}

export interface TidyGroup {
  book: TidyProposalBook | null;
  rows: TidyProposalRow[];
}

// The phone view: one group per book, in the order its first proposal appears in the rows, holding that
// book's proposals in row order; the rows about no book follow as one group with no book, in their order.
export function groupByBook(rows: readonly TidyProposalRow[], books: readonly TidyProposalBook[]): TidyGroup[] {
  const byId = bookByProposal(books);
  const groups = new Map<number, TidyGroup>();
  const loose: TidyProposalRow[] = [];
  for (const row of rows) {
    const book = byId.get(Number(row.id));
    if (!book) {
      loose.push(row);
      continue;
    }
    const key = Number(book.bookId);
    const group = groups.get(key) ?? { book, rows: [] };
    group.rows.push(row);
    groups.set(key, group);
  }
  return [...groups.values(), ...(loose.length ? [{ book: null, rows: loose }] : [])];
}

export function namesLabel(names: readonly string[]): string {
  return names.join(', ');
}

export type TidyDecision = 'accept' | 'reject';

// "3 of 3 accepted." / "11 of 11 rejected."
export function decidedMessage(decided: number, total: number, decision: TidyDecision): { text: string; color: 'success' | 'warning' } {
  const verb = decision === 'accept' ? 'accepted' : 'rejected';
  return { text: `${decided} of ${total} ${verb}.`, color: decided === total ? 'success' : 'warning' };
}

export function decideAllFailure(decision: TidyDecision): string {
  return `Could not ${decision} the suggestions.`;
}

// A suggestion under this confidence (a percentage) starts unticked when a book's suggestions are accepted.
export const lowConfidenceBelow = 50;

export const lowConfidenceNote = `Suggestions under ${lowConfidenceBelow}% confidence are left unticked; tick any you want included.`;

// The waiting suggestions of one book, in row order.
export function waitingForBook(rows: readonly TidyProposalRow[], book: TidyProposalBook): TidyProposalRow[] {
  const ids = new Set(book.proposalIds.map(Number));
  return waitingShown(rows).filter((row) => ids.has(Number(row.id)));
}

// The first row of each book in the list, where the wide layout puts that book's actions.
export function firstRowOfEachBook(rows: readonly TidyProposalRow[], books: readonly TidyProposalBook[]): Set<number> {
  const byId = bookByProposal(books);
  const seen = new Set<number>();
  const first = new Set<number>();
  for (const row of rows) {
    const book = byId.get(Number(row.id));
    if (!book || seen.has(Number(book.bookId))) continue;
    seen.add(Number(book.bookId));
    first.add(Number(row.id));
  }
  return first;
}

// The ids ticked when the book's dialog opens: all of them to reject, those at or above the low-confidence line to accept.
export function initiallyTicked(rows: readonly TidyProposalRow[], decision: TidyDecision): number[] {
  return rows
    .filter((row) => decision === 'reject' || Number(row.confidence) >= lowConfidenceBelow)
    .map((row) => Number(row.id));
}

export function bookDecisionTitle(decision: TidyDecision, bookTitle: string): string {
  return `${decision === 'accept' ? 'Accept' : 'Reject'} suggestions for ${bookTitle}?`;
}

export function bookDecisionButton(decision: TidyDecision, count: number): string {
  return `${decision === 'accept' ? 'Accept' : 'Reject'} ${count}`;
}

const shortLength = 80;

export function shortText(text: string): string {
  return text.length > shortLength ? `${text.slice(0, shortLength - 1)}…` : text;
}
