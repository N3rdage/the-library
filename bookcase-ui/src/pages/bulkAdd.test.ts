import { describe, expect, it, vi } from 'vitest';
import {
  acceptAll,
  applyLookup,
  applyMiss,
  canAcceptAll,
  createRequest,
  hasIsbn,
  newRow,
  parseAuthors,
  saveRow,
  statusChip,
  type BulkRow,
} from './bulkAdd';

const existing = {
  bookId: 1, editionId: 2, title: 'Dune', authors: 'Frank Herbert', copyCount: 1, leadWorkSubtitle: 'Book one',
  leadWorkAuthorship: 'Frank Herbert', coverUrl: 'https://c/d.jpg', publisher: 'Ace', datePrinted: '1990-05-01',
  datePrintedPrecision: 'Month', format: 'Hardcover',
};
const match = {
  isbn: '1', title: 'Emma', subtitle: null, author: 'Jane Austen', publisher: 'Penguin', genreCandidates: [],
  datePrinted: '2003-01-01', coverUrl: null, source: 'Open Library', format: 'MassMarketPaperback',
  datePrintedPrecision: 'Year', description: 'A novel.', descriptionSource: 'OpenLibrary',
};

function found(isbn: string, id = 0): BulkRow {
  const row = newRow(id, isbn);
  applyLookup(row, { existing: null, match: match as never, seriesSuggestion: null, matchedGenreIds: [3, '4'], aiGenreIds: [], subjectGenres: [] });
  return row;
}

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

describe('parseAuthors', () => {
  it('splits on commas and ampersands and trims', () => {
    expect(parseAuthors('Preston, Lincoln Child & Third ')).toEqual(['Preston', 'Lincoln Child', 'Third']);
    expect(parseAuthors(' , ')).toEqual([]);
  });
});

describe('applyLookup', () => {
  it('takes an owned edition as Found, owned, from the local library', () => {
    const row = newRow(0, '9');
    applyLookup(row, { existing: existing as never, match: match as never, seriesSuggestion: null, matchedGenreIds: [], aiGenreIds: [], subjectGenres: [] });

    expect(row).toMatchObject({
      owned: true, status: 'found', title: 'Dune', source: 'Local library', datePrinted: '1990-05', format: 'Hardcover',
    });
  });

  it('takes a match with its genre ids, formatted date and description', () => {
    const row = found('1');

    expect(row).toMatchObject({
      owned: false, status: 'found', title: 'Emma', author: 'Jane Austen', datePrinted: '2003', genreIds: [3, 4],
      description: 'A novel.', descriptionSource: 'OpenLibrary', format: 'MassMarketPaperback',
    });
  });

  it('treats no match as a miss', () => {
    const row = newRow(0, '5');
    applyLookup(row, { existing: null, match: null, seriesSuggestion: null, matchedGenreIds: [], aiGenreIds: [], subjectGenres: [] });

    expect(row).toMatchObject({ status: 'notFound', title: 'Unknown book - 5' });
    applyMiss(row);
    expect(statusChip(row)).toEqual({ label: 'Not found', color: 'error' });
  });
});

describe('createRequest', () => {
  it('uses the Blazor defaults', () => {
    const row = newRow(0, '7');
    applyMiss(row);

    const request = createRequest(row, true);

    expect(request).toMatchObject({
      title: 'Unknown book - 7', category: 'Fiction', status: 'Unread', rating: 0, copyCondition: 'Good',
      tags: ['follow-up'], work: { authors: ['Unknown'], synopsisSource: 'None' },
      edition: { isbn: '7', format: 'TradePaperback' },
    });
  });

  it('carries the edited authors, the genres and the lookup fields', () => {
    const row = found('1');
    row.author = 'A, B & C';

    const request = createRequest(row, false);

    expect(request.work).toMatchObject({ authors: ['A', 'B', 'C'], genreIds: [3, 4], synopsis: 'A novel.' });
    expect(request.edition).toMatchObject({ format: 'MassMarketPaperback', datePrinted: '2003', publisher: 'Penguin' });
    expect(request.tags).toEqual([]);
  });

  it('puts the unknown title back on a blanked title', () => {
    const row = newRow(0, '8');
    applyMiss(row);
    row.title = '  ';

    expect(createRequest(row, true).title).toBe('Unknown book - 8');
  });
});

describe('saveRow', () => {
  it('stops at a copy added to an existing edition', async () => {
    const POST = vi.fn().mockResolvedValue(answer(201, { copyId: 1 }));

    expect(await saveRow({ POST } as never, found('1'), true)).toBe(true);

    expect(POST).toHaveBeenCalledTimes(1);
    expect(POST).toHaveBeenCalledWith('/api/books/scanned-copies', { body: { isbn: '1', tags: ['follow-up'] } });
  });

  it('creates the book when there is no edition', async () => {
    const POST = vi.fn().mockResolvedValueOnce(answer(404, {})).mockResolvedValueOnce(answer(201, { bookId: 5 }));
    const row = found('1');

    expect(await saveRow({ POST } as never, row, false)).toBe(true);

    expect(POST.mock.calls[1]![0]).toBe('/api/books');
    expect(row.busy).toBe(false);
  });

  it('keeps the refusal on the row', async () => {
    const POST = vi.fn().mockResolvedValueOnce(answer(404, {})).mockResolvedValueOnce(answer(409, { detail: 'Taken.' }));
    const row = found('1');

    expect(await saveRow({ POST } as never, row, false)).toBe(false);
    expect(row.error).toBe('Taken.');
  });

  it('says so when there is no signal', async () => {
    const POST = vi.fn().mockRejectedValue(new TypeError('offline'));
    const row = found('1');

    expect(await saveRow({ POST } as never, row, false)).toBe(false);
    expect(row.error).toContain('no signal');
  });

  it('reports a refused copy without creating a book', async () => {
    const POST = vi.fn().mockResolvedValue(answer(400, { detail: 'Bad ISBN.' }));
    const row = found('1');

    expect(await saveRow({ POST } as never, row, false)).toBe(false);
    expect(POST).toHaveBeenCalledTimes(1);
    expect(row.error).toBe('Bad ISBN.');
  });
});

describe('acceptAll', () => {
  it('takes found, pending, not-owned rows in grid order and stops at a refusal', async () => {
    const owned = newRow(1, '2');
    applyLookup(owned, { existing: existing as never, match: null, seriesSuggestion: null, matchedGenreIds: [], aiGenreIds: [], subjectGenres: [] });
    const skipped = found('3', 2);
    skipped.action = 'skipped';
    const missing = newRow(3, '4');
    applyMiss(missing);
    const rows = [found('1', 0), owned, skipped, missing, found('5', 4), found('6', 5)];
    const seen: string[] = [];

    await acceptAll(rows, (row) => {
      seen.push(row.isbn);
      return Promise.resolve(row.isbn !== '5');
    });

    expect(seen).toEqual(['1', '5']);
  });

  it('is offered only while a row qualifies', () => {
    expect(canAcceptAll([newRow(0, '1')])).toBe(false);
    expect(canAcceptAll([found('1')])).toBe(true);
  });
});

describe('hasIsbn and statusChip', () => {
  it('finds an ISBN in the grid', () => {
    expect(hasIsbn([newRow(0, '12X')], '12x')).toBe(true);
    expect(hasIsbn([], '1')).toBe(false);
  });

  it('names each state', () => {
    const row = found('1');
    expect(statusChip(row).label).toBe('Found');
    expect(statusChip(newRow(1, '2')).label).toBe('Searching...');
    row.owned = true;
    expect(statusChip(row).label).toBe('In library');
    row.action = 'skipped';
    expect(statusChip(row).label).toBe('Duplicate');
  });
});
