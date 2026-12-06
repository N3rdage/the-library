import { describe, expect, it } from 'vitest';
import {
  activePairs, copyText, dismissedPairs, dismissedToggleLabel, editionDetail, editionTitle, formatPartialDate, plural, tabs,
  type DuplicateBookEdition,
} from './duplicates';

const edition: DuplicateBookEdition = {
  id: 1, isbn: '9780141036144', format: 'TradePaperback', publisherId: 2, publisherName: 'Penguin',
  datePrinted: '2020-03-01', datePrintedPrecision: 'Month', editionNumber: 2, copyLabels: ['signed', ' '],
};

describe('duplicates', () => {
  it('lists the tabs authors first', () => {
    expect(tabs.map((t) => t.label)).toEqual(['Authors', 'Works', 'Books', 'Editions']);
  });

  it('splits active from dismissed pairs', () => {
    const side = { id: 1, name: 'A', workCount: 1, canonicalAuthorId: null, canonicalName: null };
    const pair = { lower: side, higher: side, matchReason: 'Same name' };
    const pairs = [
      { ...pair, dismissed: null },
      { ...pair, dismissed: { ignoredDuplicateId: 1, dismissedAt: '2026-01-01T00:00:00Z', note: null } },
    ];
    expect(activePairs(pairs)).toHaveLength(1);
    expect(dismissedPairs(pairs)).toHaveLength(1);
  });

  it('labels the dismissed toggle', () => {
    expect(dismissedToggleLabel(tabs[0]!, false, 2)).toBe('Show dismissed authors (2)');
    expect(dismissedToggleLabel(tabs[0]!, true, 0)).toBe('Hide dismissed authors (0)');
  });

  it('pluralises', () => {
    expect(plural(1, 'work', 'works')).toBe('1 work');
    expect(plural(2, 'work', 'works')).toBe('2 works');
  });

  it('formats partial dates by precision', () => {
    expect(formatPartialDate('2020-03-05', 'Year')).toBe('2020');
    expect(formatPartialDate('2020-03-05', 'Month')).toBe('Mar 2020');
    expect(formatPartialDate('2020-03-05', 'Day')).toBe('5 Mar 2020');
  });

  it('titles and details an edition', () => {
    expect(editionTitle(edition)).toBe('Trade Paperback · edition 2');
    expect(editionTitle({ ...edition, editionNumber: null })).toBe('Trade Paperback');
    expect(editionDetail(edition)).toBe('Penguin · Mar 2020 · ISBN 9780141036144');
    expect(editionDetail({ ...edition, publisherName: null, datePrinted: null, isbn: null })).toBe('unknown publisher · no ISBN');
  });

  it('describes owned copies', () => {
    expect(copyText(edition)).toBe('2 owned copies: signed');
    expect(copyText({ ...edition, copyLabels: ['x'] })).toBe('1 owned copy: x');
    expect(copyText({ ...edition, copyLabels: [] })).toBe('0 owned copies');
  });

  it('treats a null copy label as unlabelled', () => {
    expect(copyText({ copyLabels: [null, 'signed', null] })).toBe('3 owned copies: signed');
    expect(copyText({ copyLabels: [null, null] })).toBe('2 owned copies');
  });
});
