export type ShelfDetailBook = {
  seriesName: null | string;
  seriesOrderLabel: null | string;
  firstPublishedYear: null | number | string;
};

// "(Discworld #4, 1987)", "(1987)", "(Discworld)" or "" when there is neither.
export function shelfDetail(book: ShelfDetailBook): string {
  const series = book.seriesName === null
    ? null
    : book.seriesOrderLabel === null ? book.seriesName : `${book.seriesName} #${book.seriesOrderLabel}`;
  const year = book.firstPublishedYear === null ? null : String(book.firstPublishedYear);
  const joined = [series, year].filter((part) => part !== null).join(', ');
  return joined === '' ? '' : `(${joined})`;
}
