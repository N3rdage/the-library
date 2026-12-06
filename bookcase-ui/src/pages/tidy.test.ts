import { describe, expect, it } from 'vitest';
import {
  acceptAllBody,
  acceptAllTitle,
  acceptedMessage,
  booksLabel,
  canAcceptAll,
  confidenceLabel,
  defaultFilters,
  filterQuery,
  kindItems,
  kindLabels,
  runInProgress,
  spendLabel,
  dollarLimitValue,
  usageLabel,
  startLimits,
  stateItems,
  type TidyProposalRow,
  type TidyRunRow,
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

  it('formats a run as Blazor does', () => {
    const run = { booksExamined: 12, bookLimit: 50, dollarLimit: 1, spentUsd: 0.0042 } as TidyRunRow;
    expect(booksLabel(run)).toBe('12 of 50 books');
    expect(spendLabel(run)).toBe('$0.0042 of $1.00');
    expect(spendLabel({ ...run, spentUsd: 0.5 })).toBe('$0.50 of $1.00');
    expect(spendLabel({ ...run, spentUsd: 0.12 })).toBe('$0.12 of $1.00');
    expect(spendLabel({ ...run, spentUsd: 0.125 })).toBe('$0.125 of $1.00');
    expect(spendLabel({ ...run, dollarLimit: null })).toBe('$0.0042, no limit');
  });

  it('starts from the last run of a kind, else the pilot defaults', () => {
    const info = {
      pilotBookLimit: 10,
      firstDollarLimit: 0.5,
      runs: [
        { kind: 'Cover', dollarLimit: 2, bookLimit: 40 },
        { kind: 'Cover', dollarLimit: 9, bookLimit: 90 },
      ] as TidyRunRow[],
    };
    expect(startLimits('Cover', info)).toEqual({ dollarLimit: 2, bookLimit: 40 });
    expect(startLimits('BookGenres', info)).toEqual({ dollarLimit: 0.5, bookLimit: 10 });
  });

  it('carries a null dollar limit over from the last run of the kind', () => {
    const info = {
      pilotBookLimit: 10,
      firstDollarLimit: 0.5,
      runs: [{ kind: 'Cover', dollarLimit: null, bookLimit: 40 }] as TidyRunRow[],
    };
    expect(startLimits('Cover', info)).toEqual({ dollarLimit: null, bookLimit: 40 });
  });

  it('reads a blank dollar limit as none', () => {
    expect(dollarLimitValue('')).toBeNull();
    expect(dollarLimitValue(null)).toBeNull();
    expect(dollarLimitValue(0.5)).toBe(0.5);
    expect(dollarLimitValue('2')).toBe(2);
    expect(dollarLimitValue('abc')).toBeNull();
  });

  it('words a run\'s tokens and cost', () => {
    const run = { inputTokens: 1234, outputTokens: 567, spentUsd: 0.42, unpricedModels: [] as string[] } as TidyRunRow;
    expect(usageLabel(run)).toBe('1,234 in / 567 out tokens, about $0.42');
    expect(usageLabel({ ...run, unpricedModels: ['model-a', 'model-b'] })).toBe(
      '1,234 in / 567 out tokens, about $0.42 (not priced: model-a, model-b)');
    expect(usageLabel({ ...run, spentUsd: 0, unpricedModels: ['model-a'] })).toBe('1,234 in / 567 out tokens, not priced: model-a');
    expect(usageLabel({ ...run, spentUsd: 0 })).toBe('1,234 in / 567 out tokens, about $0.00');
  });

  it('knows when a run is running', () => {
    expect(runInProgress([{ state: 'Finished' }, { state: 'Running' }] as TidyRunRow[])).toBe(true);
    expect(runInProgress([{ state: 'Failed' }] as TidyRunRow[])).toBe(false);
  });
});
