import { describe, expect, it } from 'vitest';
import { candidateDetails } from './candidateDetails';
import type { BookSearchCandidate } from './lookupMapping';

const base: BookSearchCandidate = {
  workKey: '/works/1',
  title: 'Dune',
  author: null,
  firstPublishYear: null,
  editionCount: null,
  coverUrl: null,
  openLibraryUrl: null,
  source: 'Open Library',
};

describe('candidateDetails', () => {
  it('summarises author, year and first publisher', () => {
    const result = candidateDetails({ ...base, author: 'Frank Herbert', firstPublishYear: 1965, publishers: ['Ace', 'Gollancz'] });

    expect(result.summary).toBe('Frank Herbert · 1965 · Ace');
  });

  it('uses the edition year when the earliest and latest agree', () => {
    const result = candidateDetails({ ...base, firstPublishYear: 1965, earliestEditionYear: 1990, latestEditionYear: 1990 });

    expect(result.details).toContainEqual({ label: 'Year', value: '1990' });
  });

  it('uses the span when the edition years differ', () => {
    const result = candidateDetails({ ...base, firstPublishYear: 1900, earliestEditionYear: 1903, latestEditionYear: 1968 });

    expect(result.details).toContainEqual({ label: 'Year', value: '1903–1968' });
  });

  it('lists every present field and leaves out the empty ones', () => {
    const result = candidateDetails({
      ...base,
      author: 'Frank Herbert',
      subtitle: 'A novel',
      publishers: ['Ace', 'Gollancz'],
      format: 'Paperback',
      editionStatement: 'Second edition',
      isbn: '9780441013593',
      source: 'Trove',
      isEdition: true,
    });

    expect(result.details).toEqual([
      { label: 'Subtitle', value: 'A novel' },
      { label: 'Author', value: 'Frank Herbert' },
      { label: 'Publisher', value: 'Ace, Gollancz' },
      { label: 'Format', value: 'Paperback' },
      { label: 'Edition', value: 'Second edition' },
      { label: 'ISBN', value: '9780441013593' },
      { label: 'Source', value: 'Trove' },
    ]);
  });

  it('falls back to the edition number and drops blank text', () => {
    const result = candidateDetails({ ...base, editionStatement: '  ', editionNumber: 3, publishers: [' '], isbn: '' });

    expect(result.summary).toBe('');
    expect(result.details).toEqual([
      { label: 'Edition', value: 'Edition 3' },
      { label: 'Source', value: 'Open Library' },
    ]);
  });
});
