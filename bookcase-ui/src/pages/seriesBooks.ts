// Pure logic for the Books card on the series edit page.

export interface SeriesBook {
  id: number;
  title: string;
  author: string;
  seriesOrder: number | null;
  seriesOrderDisplay: string | null;
}

export const seriesOrderHelp = [
  'The # box on each book is its position in the series. Type a whole number such as 4, or a label such as 4.5 for a novella that sits between books 4 and 5, or 1A.',
  'Books sort by the leading whole number, and the label you typed is what you see. A book labelled 4.5 sorts with book 4. Numbers below 1 are ignored, and a label with no leading number, such as II, is kept but sorts after the numbered books.',
];

/** The label shown in a row's order box: the display override, else the whole number, else blank. */
export function orderLabel(book: Pick<SeriesBook, 'seriesOrder' | 'seriesOrderDisplay'>): string {
  if (book.seriesOrderDisplay && book.seriesOrderDisplay.trim() !== '') return book.seriesOrderDisplay;
  return book.seriesOrder === null ? '' : String(book.seriesOrder);
}

/** Order ascending with null order last, then title; returns a new array. */
export function sortBooks(books: readonly SeriesBook[]): SeriesBook[] {
  return [...books].sort((a, b) => {
    if (a.seriesOrder !== b.seriesOrder) {
      if (a.seriesOrder === null) return 1;
      if (b.seriesOrder === null) return -1;
      return a.seriesOrder - b.seriesOrder;
    }
    return a.title.localeCompare(b.title);
  });
}

/** Normalises an API row, whose int ids and orders the generated types allow as number or string. */
export function toSeriesBook(row: {
  id: number | string;
  title: string;
  author: string;
  seriesOrder: null | number | string;
  seriesOrderDisplay: null | string;
}): SeriesBook {
  return {
    id: Number(row.id),
    title: row.title,
    author: row.author,
    seriesOrder: row.seriesOrder === null ? null : Number(row.seriesOrder),
    seriesOrderDisplay: row.seriesOrderDisplay,
  };
}
