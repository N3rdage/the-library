import type { components } from '../api/schema';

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

export function acceptedMessage(accepted: number, total: number): { text: string; color: 'success' | 'warning' } {
  return { text: `${accepted} of ${total} accepted.`, color: accepted === total ? 'success' : 'warning' };
}
