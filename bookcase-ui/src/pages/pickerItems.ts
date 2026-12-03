import type { components } from '../api/schema';

type Schemas = components['schemas'];
export type SeriesPickerOption = Schemas['SeriesPickerOption'];
export type GenrePickerOption = Schemas['GenrePickerOption'];

// One row of the series dropdown: an existing series, or the explicit "Add" row
// that creates a new one by name. Free text alone never becomes a series.
export interface SeriesItem {
  key: string;
  title: string;
  seriesId: number | null;
  name: string;
}

export interface GenreItem {
  value: number;
  title: string;
}

export function existingSeriesItem(option: SeriesPickerOption): SeriesItem {
  return { key: `series-${option.id}`, title: option.name, seriesId: Number(option.id), name: option.name };
}

export function newSeriesItem(name: string): SeriesItem {
  return { key: 'series-new', title: `Add "${name}"`, seriesId: null, name };
}

// The row for the series the form holds, so the field can show it whatever the
// dropdown currently lists.
export function chosenSeriesItem(seriesId: number | null, name: string): SeriesItem | null {
  if (name.trim() === '') return null;
  return { key: seriesId === null ? 'series-new' : `series-${seriesId}`, title: name, seriesId, name };
}

// Existing series containing the typed text, then an Add row unless a series
// already carries exactly that name (ignoring case).
export function buildSeriesItems(options: SeriesPickerOption[], query: string): SeriesItem[] {
  const text = query.trim();
  const lowered = text.toLowerCase();
  const matches = options.filter((option) => option.name.toLowerCase().includes(lowered)).map(existingSeriesItem);
  const exact = options.some((option) => option.name.toLowerCase() === lowered);
  return text === '' || exact ? matches : [...matches, newSeriesItem(text)];
}

export function genreLabel(option: GenrePickerOption): string {
  return option.parentName ? `${option.parentName} › ${option.name}` : option.name;
}

export function buildGenreItems(options: GenrePickerOption[]): GenreItem[] {
  return options.map((option) => ({ value: Number(option.id), title: genreLabel(option) }));
}
