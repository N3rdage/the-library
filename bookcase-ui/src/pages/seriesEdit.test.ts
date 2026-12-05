import { describe, expect, it } from 'vitest';
import {
  authorError,
  expectedCountError,
  nameError,
  parseExpectedCount,
  showsExpectedCount,
  toRequest,
  type SeriesForm,
} from './seriesEdit';

const form: SeriesForm = {
  name: '  Foundation ',
  author: ' Isaac Asimov ',
  type: 'Series',
  expectedCount: '7',
  description: '  ',
};

describe('seriesEdit', () => {
  it('shows the expected count for a series only', () => {
    expect(showsExpectedCount('Series')).toBe(true);
    expect(showsExpectedCount('Collection')).toBe(false);
  });

  it('builds a trimmed request with blanks as null', () => {
    expect(toRequest(form)).toEqual({
      name: 'Foundation',
      author: 'Isaac Asimov',
      type: 'Series',
      expectedCount: 7,
      description: null,
    });
  });

  it('sends no expected count for a collection', () => {
    expect(toRequest({ ...form, type: 'Collection' }).expectedCount).toBeNull();
  });

  it('parses whole numbers only', () => {
    expect(parseExpectedCount(' 12 ')).toBe(12);
    expect(parseExpectedCount('')).toBeNull();
    expect(parseExpectedCount('2.5')).toBeNull();
    expect(parseExpectedCount('-1')).toBeNull();
  });

  it('flags a bad expected count but not an empty one', () => {
    expect(expectedCountError('')).toBeUndefined();
    expect(expectedCountError('3')).toBeUndefined();
    expect(expectedCountError('0')).toBeDefined();
    expect(expectedCountError('x')).toBeDefined();
  });

  it('flags names and authors that are too long', () => {
    expect(nameError('a'.repeat(300))).toBeUndefined();
    expect(nameError('a'.repeat(301))).toBeDefined();
    expect(authorError('a'.repeat(200))).toBeUndefined();
    expect(authorError('a'.repeat(201))).toBeDefined();
  });
});
