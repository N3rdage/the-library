import { describe, expect, it } from 'vitest';
import { completion } from './seriesList';

const item = { id: 1, name: 'Foundation', author: null, type: 'Series' as const, bookCount: 3, expectedCount: 7 };

describe('completion', () => {
  it('shows progress in amber while a series is short of its expected count', () => {
    expect(completion(item)).toEqual({ text: '3 / 7', color: 'warning' });
  });

  it('shows progress in green once the expected count is reached or passed', () => {
    expect(completion({ ...item, bookCount: 7 })).toEqual({ text: '7 / 7', color: 'success' });
    expect(completion({ ...item, bookCount: 8 })).toEqual({ text: '8 / 7', color: 'success' });
  });

  it('counts books when no expected count is set', () => {
    expect(completion({ ...item, expectedCount: null })).toEqual({ text: '3 books', color: undefined });
  });

  it('counts books for a collection even with an expected count', () => {
    expect(completion({ ...item, type: 'Collection' })).toEqual({ text: '3 books', color: undefined });
  });
});
