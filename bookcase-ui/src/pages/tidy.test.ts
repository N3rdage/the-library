import { describe, expect, it } from 'vitest';
import {
  acceptAllBody,
  acceptAllTitle,
  acceptedMessage,
  canAcceptAll,
  confidenceLabel,
  defaultFilters,
  filterQuery,
  kindItems,
  kindLabels,
  stateItems,
  type TidyProposalRow,
} from './tidy';

const row = (id: number, state: TidyProposalRow['state']) => ({ id, state }) as TidyProposalRow;

describe('tidy', () => {
  it('labels every kind as Blazor does', () => {
    expect(Object.values(kindLabels)).toEqual([
      'Book genres', 'Genre merge', 'Genre rename', 'Missing works', 'Cover',
      'Synopsis from the catalogues', 'Tidy catalogue synopses', 'Suggest missing synopses', 'Suggest book synopses',
    ]);
  });

  it('offers All first in both filters', () => {
    expect(kindItems[0]).toEqual({ title: 'All kinds', value: null });
    expect(kindItems).toHaveLength(10);
    expect(stateItems.map((s) => s.title)).toEqual(['All states', 'Waiting', 'Accepted', 'Rejected']);
  });

  it('defaults to waiting suggestions of any kind and leaves "All" out of the query', () => {
    expect(filterQuery(defaultFilters)).toEqual({ state: 'Waiting' });
    expect(filterQuery({ kind: 'Cover', state: null })).toEqual({ kind: 'Cover' });
    expect(filterQuery({ kind: null, state: null })).toEqual({});
  });

  it('formats confidence', () => {
    expect(confidenceLabel(85)).toBe('85%');
  });

  it('allows accept all only with a waiting row and nothing in flight', () => {
    const rows = [row(1, 'Accepted'), row(2, 'Waiting')];
    expect(canAcceptAll(rows, false, 0)).toBe(true);
    expect(canAcceptAll([row(1, 'Rejected')], false, 0)).toBe(false);
    expect(canAcceptAll(rows, true, 0)).toBe(false);
    expect(canAcceptAll(rows, false, 1)).toBe(false);
  });

  it('words the confirmation by count', () => {
    expect(acceptAllTitle(1)).toBe('Accept 1 suggestion?');
    expect(acceptAllTitle(3)).toBe('Accept 3 suggestions?');
    expect(acceptAllBody(1)).toBe('The 1 waiting suggestion shown will be applied to your library. Any that cannot be applied stay waiting and show why.');
    expect(acceptAllBody(2)).toContain('The 2 waiting suggestions shown');
  });

  it('chooses success only when all were accepted', () => {
    expect(acceptedMessage(3, 3)).toEqual({ text: '3 of 3 accepted.', color: 'success' });
    expect(acceptedMessage(2, 3)).toEqual({ text: '2 of 3 accepted.', color: 'warning' });
  });
});
