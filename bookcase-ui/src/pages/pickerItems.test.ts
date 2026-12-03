import { describe, expect, it } from 'vitest';
import { buildGenreItems, buildSeriesItems, chosenSeriesItem, genreLabel, type SeriesPickerOption } from './pickerItems';

const options: SeriesPickerOption[] = [
  { id: 1, name: 'Dune Chronicles', type: 'Series' },
  { id: 2, name: 'Foundation', type: 'Series' },
];

describe('buildSeriesItems', () => {
  it('lists every series and no Add row for blank text', () => {
    const items = buildSeriesItems(options, '  ');

    expect(items.map((item) => item.title)).toEqual(['Dune Chronicles', 'Foundation']);
  });

  it('lists matches containing the text, then an Add row for it', () => {
    const items = buildSeriesItems(options, 'dune');

    expect(items.map((item) => item.title)).toEqual(['Dune Chronicles', 'Add "dune"']);
    expect(items[0]).toMatchObject({ seriesId: 1, name: 'Dune Chronicles' });
    expect(items[1]).toMatchObject({ seriesId: null, name: 'dune' });
  });

  it('offers no Add row when a series has exactly that name, ignoring case', () => {
    const items = buildSeriesItems(options, ' foundation ');

    expect(items.map((item) => item.title)).toEqual(['Foundation']);
  });

  it('offers only the Add row when nothing matches', () => {
    expect(buildSeriesItems(options, 'Hyperion').map((item) => item.title)).toEqual(['Add "Hyperion"']);
  });
});

describe('chosenSeriesItem', () => {
  it('is null without a name, and carries the id and name otherwise', () => {
    expect(chosenSeriesItem(null, '')).toBeNull();
    expect(chosenSeriesItem(2, 'Foundation')).toMatchObject({ seriesId: 2, name: 'Foundation', title: 'Foundation' });
    expect(chosenSeriesItem(null, 'Hyperion')).toMatchObject({ seriesId: null, name: 'Hyperion' });
  });
});

describe('genre items', () => {
  it('labels a child with its parent and a top-level genre by name', () => {
    expect(genreLabel({ id: 3, name: 'Space opera', parentGenreId: 1, parentName: 'Science fiction' })).toBe(
      'Science fiction › Space opera',
    );
    expect(genreLabel({ id: 1, name: 'Science fiction', parentGenreId: null, parentName: null })).toBe('Science fiction');
  });

  it('turns the options into numeric values with labels', () => {
    expect(buildGenreItems([{ id: '3', name: 'Space opera', parentGenreId: 1, parentName: 'Science fiction' }])).toEqual([
      { value: 3, title: 'Science fiction › Space opera' },
    ]);
  });
});
