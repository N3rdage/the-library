import { describe, expect, it } from 'vitest';
import {
  booksRequest,
  genreItems,
  optionItems,
  queryFromState,
  sameFilters,
  showingLine,
  stateFromQuery,
  subtitleLine,
  worksLine,
  type LibraryListState,
} from './libraryList';

const bare: LibraryListState = {
  q: '', page: 1, category: '', genre: 0, tag: 0, series: 0, status: '', author: '', removed: false,
};

describe('stateFromQuery', () => {
  it('defaults to no search, no filters and page 1', () => {
    expect(stateFromQuery({})).toEqual(bare);
  });

  it('reads q and page', () => {
    expect(stateFromQuery({ q: ' dune ', page: '3' })).toEqual({ ...bare, q: 'dune', page: 3 });
  });

  it('reads each filter under the Blazor name', () => {
    const query = { category: 'NonFiction', genre: '-1', tag: '4', series: '7', status: 'reading', author: ' Iain M. Banks ', removed: 'true' };

    expect(stateFromQuery(query)).toEqual({
      ...bare, category: 'NonFiction', genre: -1, tag: 4, series: 7, status: 'Reading', author: 'Iain M. Banks', removed: true,
    });
  });

  it('takes the first of a repeated parameter', () => {
    expect(stateFromQuery({ q: ['a', 'b'], page: ['2', '4'] })).toEqual({ ...bare, q: 'a', page: 2 });
  });

  it.each(['0', '-2', 'x', '1.5', ''])('treats page "%s" as page 1', (page) => {
    expect(stateFromQuery({ page }).page).toBe(1);
  });

  it.each(['x', '1.5', '-2', ''])('treats genre and series "%s" as all', (value) => {
    expect(stateFromQuery({ genre: value, series: value })).toMatchObject({ genre: 0, series: 0 });
  });

  it.each(['x', '-1', '0', ''])('treats tag "%s" as all', (tag) => {
    expect(stateFromQuery({ tag }).tag).toBe(0);
  });

  it('drops an unknown category and status, and a removed that is not true', () => {
    expect(stateFromQuery({ category: 'Poetry', status: 'Lost', removed: 'yes' })).toEqual(bare);
  });

  it('ignores a null value', () => {
    expect(stateFromQuery({ q: null, page: null, author: null })).toEqual(bare);
  });
});

describe('queryFromState', () => {
  it('leaves out the defaults', () => {
    expect(queryFromState(bare)).toEqual({});
  });

  it('writes q and page when set', () => {
    expect(queryFromState({ ...bare, q: 'dune', page: 2 })).toEqual({ q: 'dune', page: '2' });
  });

  it('writes each filter that is set', () => {
    const state: LibraryListState = {
      ...bare, category: 'Fiction', genre: -1, tag: 4, series: 7, status: 'Unread', author: 'Iain M. Banks', removed: true,
    };

    expect(queryFromState(state)).toEqual({
      category: 'Fiction', genre: '-1', tag: '4', series: '7', status: 'Unread', author: 'Iain M. Banks', removed: 'true',
    });
  });

  it('round-trips through stateFromQuery', () => {
    const state: LibraryListState = { ...bare, q: 'x', page: 3, genre: 2, status: 'Read', removed: true };

    expect(stateFromQuery(queryFromState(state) as Record<string, string>)).toEqual(state);
  });
});

describe('booksRequest', () => {
  it('sends only the page for the bare state', () => {
    expect(booksRequest(bare)).toEqual({ page: 1 });
  });

  it('passes each filter straight through', () => {
    const state: LibraryListState = {
      ...bare, q: 'x', category: 'Fiction', genre: -1, tag: 4, series: 7, status: 'Read', author: 'A', removed: true, page: 2,
    };

    expect(booksRequest(state)).toEqual({
      q: 'x', category: 'Fiction', genre: -1, tag: 4, series: 7, status: 'Read', author: 'A', removed: true, page: 2,
    });
  });
});

describe('sameFilters', () => {
  it('ignores the page only', () => {
    expect(sameFilters({ ...bare, page: 2 }, bare)).toBe(true);
    expect(sameFilters({ ...bare, tag: 1 }, bare)).toBe(false);
  });
});

describe('dropdown items', () => {
  const genres = [
    { id: 1, name: 'Fiction', parentGenreId: null },
    { id: 5, name: 'Crime', parentGenreId: 1 },
    { id: 2, name: 'Science', parentGenreId: null },
  ];

  it('lists All and (no genre) first, then each genre in order with children indented', () => {
    expect(genreItems(genres)).toEqual([
      { title: 'All', value: 0 },
      { title: '(no genre)', value: -1 },
      { title: 'Fiction', value: 1 },
      { title: '    Crime', value: 5 },
      { title: 'Science', value: 2 },
    ]);
  });

  it('lists All, the optional "(no ...)" bucket, then the options', () => {
    const options = [{ id: '3', name: 'Discworld' }];

    expect(optionItems(options)).toEqual([{ title: 'All', value: 0 }, { title: 'Discworld', value: 3 }]);
    expect(optionItems(options, '(no series)')).toEqual([
      { title: 'All', value: 0 },
      { title: '(no series)', value: -1 },
      { title: 'Discworld', value: 3 },
    ]);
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
