import { describe, expect, it } from 'vitest';
import { queryFromState, showingLine, stateFromQuery, subtitleLine, worksLine } from './libraryList';

describe('stateFromQuery', () => {
  it('defaults to no search and page 1', () => {
    expect(stateFromQuery({})).toEqual({ q: '', page: 1 });
  });

  it('reads q and page', () => {
    expect(stateFromQuery({ q: ' dune ', page: '3' })).toEqual({ q: 'dune', page: 3 });
  });

  it('takes the first of a repeated parameter', () => {
    expect(stateFromQuery({ q: ['a', 'b'], page: ['2', '4'] })).toEqual({ q: 'a', page: 2 });
  });

  it.each(['0', '-2', 'x', '1.5', ''])('treats page "%s" as page 1', (page) => {
    expect(stateFromQuery({ page }).page).toBe(1);
  });

  it('ignores a null value', () => {
    expect(stateFromQuery({ q: null, page: null })).toEqual({ q: '', page: 1 });
  });
});

describe('queryFromState', () => {
  it('leaves out the defaults', () => {
    expect(queryFromState({ q: '', page: 1 })).toEqual({});
  });

  it('writes q and page when set', () => {
    expect(queryFromState({ q: 'dune', page: 2 })).toEqual({ q: 'dune', page: '2' });
  });
});

describe('row text', () => {
  it('counts works only above one', () => {
    expect(worksLine(1)).toBe('');
    expect(worksLine(0)).toBe('');
    expect(worksLine(3)).toBe('3 works');
    expect(worksLine('2')).toBe('2 works');
  });

  it('prefers the subtitle to the works count', () => {
    expect(subtitleLine('A Novel', 3)).toBe('A Novel');
    expect(subtitleLine(null, 3)).toBe('3 works');
    expect(subtitleLine('  ', 2)).toBe('2 works');
    expect(subtitleLine(undefined, 1)).toBe('');
  });
});

describe('showingLine', () => {
  it('gives the range on a full page', () => {
    expect(showingLine(2, 53)).toBe('Showing 21–40 of 53 books');
  });

  it('stops at the total on the last page', () => {
    expect(showingLine(3, 53)).toBe('Showing 41–53 of 53 books');
  });
});
