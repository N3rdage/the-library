import { describe, expect, it } from 'vitest';
import { buildTree, mergeTargets, moveSummary, parentOptions, workCountText, type GenreItem } from './genreTree';

const genre = (id: number, name: string, parentGenreId: number | null = null, workCount = 0, childCount = 0): GenreItem => ({
  id,
  name,
  parentGenreId,
  workCount,
  childCount,
});

const genres = [
  genre(3, 'Space opera', 2),
  genre(1, 'Fiction'),
  genre(2, 'Sci-fi', 1),
  genre(4, 'fantasy', 1),
  genre(5, 'Biography'),
  genre(6, 'Hard SF', 2),
];

describe('buildTree', () => {
  it('lists top-level genres by name, each followed by its sub-genres with depth', () => {
    expect(buildTree(genres).map((row) => [row.genre.name, row.depth])).toEqual([
      ['Biography', 0],
      ['Fiction', 0],
      ['fantasy', 1],
      ['Sci-fi', 1],
      ['Hard SF', 2],
      ['Space opera', 2],
    ]);
  });
});

describe('mergeTargets', () => {
  it('leaves out the genre and all its descendants', () => {
    expect(mergeTargets(genres, 2).map((g) => g.name).sort()).toEqual(['Biography', 'Fiction', 'fantasy']);
  });

  it('offers every other genre for a leaf', () => {
    expect(mergeTargets(genres, 5)).toHaveLength(5);
  });
});

describe('parentOptions', () => {
  it('starts with Top level and indents by depth', () => {
    const options = parentOptions(buildTree(genres));

    expect(options.slice(0, 4).map((o) => [o.title, o.value])).toEqual([
      ['Top level', null],
      ['Biography', 5],
      ['Fiction', 1],
      ['-fantasy', 4],
    ]);
    expect(options[5]!.title).toBe('--Hard SF');
  });
});

describe('wording', () => {
  it('pluralises works and sub-genres', () => {
    expect(workCountText(1)).toBe('1 work');
    expect(workCountText(0)).toBe('0 works');
    expect(moveSummary(genre(1, 'A', null, 1, 0))).toBe('1 work');
    expect(moveSummary(genre(1, 'A', null, 3, 1))).toBe('3 works and 1 sub-genre');
    expect(moveSummary(genre(1, 'A', null, 0, 2))).toBe('0 works and 2 sub-genres');
  });
});
