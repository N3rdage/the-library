import 'fake-indexeddb/auto';
import { deleteDB, openDB } from 'idb';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  applySnapshot,
  catalogDatabaseName,
  findBookByIsbn,
  getCatalogMeta,
  getSeriesGaps,
  refreshCatalog,
  type CatalogSnapshot,
} from './catalogStore';

afterEach(async () => {
  await deleteDB(catalogDatabaseName);
});

function book(id: number, title: string, isbns: string[] = []): CatalogSnapshot['books'][number] {
  return {
    id,
    title,
    primaryAuthor: 'Someone',
    allAuthors: [{ name: 'Someone', role: 'Author' }],
    status: 'Unread',
    rating: 0,
    isbns,
    seriesId: null,
    seriesOrder: null,
    coverUrl: null,
    editions: null,
    works: null,
    seriesOrderDisplay: null,
  };
}

function snapshot(overrides: Partial<CatalogSnapshot> = {}): CatalogSnapshot {
  return {
    version: 'abc',
    syncedAt: '2026-06-01T10:00:00Z',
    books: [book(1, 'Dune', ['9780441172719']), book(2, 'Emma')],
    authors: [{ id: 1, name: 'Herbert', canonicalId: 1, bookCount: 1 }],
    series: [{ id: 1, name: 'Dune', type: 'Series', expectedCount: 6 }],
    latestUpdatedAt: '2026-05-31T09:00:00Z',
    deletedIds: [],
    ...overrides,
  };
}

async function readAll(store: string) {
  const db = await openDB(catalogDatabaseName);
  try {
    return await db.getAll(store);
  } finally {
    db.close();
  }
}

function clientAnswering(data: CatalogSnapshot) {
  const get = vi.fn().mockResolvedValue({ data, response: { ok: true, status: 200 } });
  return { client: { GET: get } as never, get };
}

describe('catalogStore', () => {
  it('has no meta before anything was fetched', async () => {
    expect(await getCatalogMeta()).toBeUndefined();
  });

  it('stores a full snapshot and its meta', async () => {
    const meta = await applySnapshot(snapshot(), { delta: false });

    expect(meta).toEqual({
      version: 'abc',
      syncedAt: '2026-06-01T10:00:00Z',
      latestUpdatedAt: '2026-05-31T09:00:00Z',
      bookCount: 2,
      authorCount: 1,
    });
    expect(await getCatalogMeta()).toEqual(meta);
    expect((await readAll('books')).map((b) => b.title)).toEqual(['Dune', 'Emma']);
  });

  it('indexes books by each ISBN', async () => {
    await applySnapshot(snapshot(), { delta: false });
    const db = await openDB(catalogDatabaseName);
    const found = await db.getAllFromIndex('books', 'isbns', '9780441172719');
    db.close();

    expect(found.map((b) => b.title)).toEqual(['Dune']);
  });

  it('replaces the whole catalogue on a full snapshot', async () => {
    await applySnapshot(snapshot(), { delta: false });
    await applySnapshot(snapshot({ books: [book(3, 'Ulysses')] }), { delta: false });

    expect((await readAll('books')).map((b) => b.title)).toEqual(['Ulysses']);
  });

  it('upserts changed and new books on a delta', async () => {
    await applySnapshot(snapshot(), { delta: false });
    const meta = await applySnapshot(
      snapshot({
        books: [book(2, 'Emma (revised)'), book(3, 'Ulysses')],
        latestUpdatedAt: '2026-06-02T09:00:00Z',
      }),
      { delta: true },
    );

    expect((await readAll('books')).map((b) => b.title)).toEqual(['Dune', 'Emma (revised)', 'Ulysses']);
    expect(meta.bookCount).toBe(3);
    expect(meta.latestUpdatedAt).toBe('2026-06-02T09:00:00Z');
  });

  it('removes the books named in deletedIds on a delta', async () => {
    await applySnapshot(snapshot(), { delta: false });
    const meta = await applySnapshot(snapshot({ books: [], deletedIds: [1] }), { delta: true });

    expect((await readAll('books')).map((b) => b.title)).toEqual(['Emma']);
    expect(meta.bookCount).toBe(1);
  });

  it('replaces authors and series on a delta', async () => {
    await applySnapshot(snapshot(), { delta: false });
    await applySnapshot(
      snapshot({
        books: [],
        authors: [{ id: 2, name: 'Austen', canonicalId: 2, bookCount: 1 }],
        series: [],
      }),
      { delta: true },
    );

    expect((await readAll('authors')).map((a) => a.name)).toEqual(['Austen']);
    expect(await readAll('series')).toEqual([]);
  });

  it('fetches everything first, then only what changed since the watermark', async () => {
    const first = clientAnswering(snapshot());
    await refreshCatalog(first.client);
    expect(first.get).toHaveBeenCalledWith('/api/catalog-snapshot', { params: { query: {} } });

    const second = clientAnswering(
      snapshot({ books: [book(3, 'Ulysses')], latestUpdatedAt: '2026-06-02T09:00:00Z' }),
    );
    const meta = await refreshCatalog(second.client);

    expect(second.get).toHaveBeenCalledWith('/api/catalog-snapshot', {
      params: { query: { since: '2026-05-31T09:00:00Z' } },
    });
    expect(meta.bookCount).toBe(3);
    expect(meta.latestUpdatedAt).toBe('2026-06-02T09:00:00Z');
  });

  it('takes a full snapshot when the delta comes from a different version', async () => {
    await refreshCatalog(clientAnswering(snapshot()).client);

    const get = vi
      .fn()
      .mockResolvedValueOnce({
        data: snapshot({ version: 'def', books: [book(3, 'Ulysses')] }),
        response: { ok: true, status: 200 },
      })
      .mockResolvedValueOnce({
        data: snapshot({ version: 'def', books: [book(3, 'Ulysses'), book(4, 'Persuasion')] }),
        response: { ok: true, status: 200 },
      });
    const meta = await refreshCatalog({ GET: get });

    expect(get).toHaveBeenNthCalledWith(1, '/api/catalog-snapshot', {
      params: { query: { since: '2026-05-31T09:00:00Z' } },
    });
    expect(get).toHaveBeenNthCalledWith(2, '/api/catalog-snapshot', { params: { query: {} } });
    expect(meta.version).toBe('def');
    expect((await readAll('books')).map((b) => b.title)).toEqual(['Ulysses', 'Persuasion']);
  });

  it('finds a book by ISBN with its series name', async () => {
    await applySnapshot(
      snapshot({ books: [{ ...book(1, 'Dune', ['9780441172719']), seriesId: 1, seriesOrder: 1 }, book(2, 'Emma')] }),
      { delta: false },
    );

    const match = await findBookByIsbn('9780441172719');

    expect(match?.book.title).toBe('Dune');
    expect(match?.seriesName).toBe('Dune');
  });

  it('finds a book without a series, and nothing for an unknown ISBN', async () => {
    await applySnapshot(snapshot({ books: [book(2, 'Emma', ['080442957X'])] }), { delta: false });

    expect((await findBookByIsbn('080442957X'))?.seriesName).toBeUndefined();
    expect(await findBookByIsbn('9780000000002')).toBeUndefined();
  });

  it('finds the gaps in a started series from the saved catalogue', async () => {
    await applySnapshot(
      snapshot({ books: [{ ...book(1, 'Dune'), seriesId: 1, seriesOrder: 1 }, { ...book(2, 'Dune Messiah'), seriesId: 1, seriesOrder: 2 }, book(3, 'Emma')] }),
      { delta: false },
    );

    expect(await getSeriesGaps()).toEqual([
      { seriesId: 1, seriesName: 'Dune', seriesType: 'Series', expectedCount: 6, ownedCount: 2, missingOrders: [3, 4, 5, 6] },
    ]);
  });

  it('leaves the store untouched when the server answers with an error', async () => {
    await applySnapshot(snapshot(), { delta: false });
    const get = vi.fn().mockResolvedValue({ data: undefined, response: { ok: false, status: 500 } });

    await expect(refreshCatalog({ GET: get })).rejects.toThrow('500');

    expect((await getCatalogMeta())?.bookCount).toBe(2);
    expect(await readAll('books')).toHaveLength(2);
  });

  it('leaves the store untouched when the request throws', async () => {
    await applySnapshot(snapshot(), { delta: false });
    const get = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));

    await expect(refreshCatalog({ GET: get })).rejects.toThrow('Failed to fetch');

    expect((await getCatalogMeta())?.latestUpdatedAt).toBe('2026-05-31T09:00:00Z');
    expect(await readAll('books')).toHaveLength(2);
  });
});
