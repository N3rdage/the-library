import { describe, expect, it } from 'vitest';
import { shelfDetail } from './shelfOrder';

describe('shelfDetail', () => {
  it('joins the series with its number and the year', () => {
    expect(shelfDetail({ seriesName: 'Discworld', seriesOrderLabel: '4', firstPublishedYear: 1987 })).toBe('(Discworld #4, 1987)');
  });

  it('shows the series name alone when it has no number', () => {
    expect(shelfDetail({ seriesName: 'Discworld', seriesOrderLabel: null, firstPublishedYear: null })).toBe('(Discworld)');
  });

  it('shows the year alone when there is no series', () => {
    expect(shelfDetail({ seriesName: null, seriesOrderLabel: null, firstPublishedYear: 1987 })).toBe('(1987)');
  });

  it('is empty when there is neither', () => {
    expect(shelfDetail({ seriesName: null, seriesOrderLabel: null, firstPublishedYear: null })).toBe('');
  });
});
