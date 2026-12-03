import { openDB, type IDBPDatabase } from 'idb';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';

// The offline catalogue for the bookshop. Its own database: the Blazor
// /bookshop page owns `booktracker-catalog`, and the two must not share it.
export const catalogDatabaseName = 'bookcase-catalog';
export const catalogDatabaseVersion = 1;

export type CatalogSnapshot = components['schemas']['CatalogSnapshot'];

export interface CatalogMeta {
  version: string;
  syncedAt: string;
  // Sent as `since` on the next refresh.
  latestUpdatedAt: string;
  bookCount: number;
  authorCount: number;
}

const metaKey = 'catalog';

async function openCatalog(): Promise<IDBPDatabase> {
  return openDB(catalogDatabaseName, catalogDatabaseVersion, {
    upgrade(upgrading) {
      const books = upgrading.createObjectStore('books', { keyPath: 'id' });
      books.createIndex('isbns', 'isbns', { multiEntry: true });
      const authors = upgrading.createObjectStore('authors', { keyPath: 'id' });
      authors.createIndex('canonicalId', 'canonicalId');
      upgrading.createObjectStore('series', { keyPath: 'id' });
      upgrading.createObjectStore('meta');
    },
  });
}

async function withCatalog<T>(operation: (db: IDBPDatabase) => Promise<T>): Promise<T> {
  const db = await openCatalog();
  try {
    return await operation(db);
  } finally {
    db.close();
  }
}

// A full snapshot replaces everything. A delta upserts the books it lists,
// replaces authors and series (the server always lists them in full) and drops
// the books named in deletedIds. Either way it is one transaction, so a failure
// leaves the earlier catalogue as it was.
export async function applySnapshot(snapshot: CatalogSnapshot, options: { delta: boolean }): Promise<CatalogMeta> {
  return withCatalog(async (db) => {
    const tx = db.transaction(['books', 'authors', 'series', 'meta'], 'readwrite');
    const books = tx.objectStore('books');
    const authors = tx.objectStore('authors');
    const series = tx.objectStore('series');

    if (!options.delta) await books.clear();
    await authors.clear();
    await series.clear();

    for (const id of options.delta ? (snapshot.deletedIds ?? []) : []) await books.delete(id);
    for (const book of snapshot.books) await books.put(book);
    for (const author of snapshot.authors) await authors.put(author);
    for (const item of snapshot.series) await series.put(item);

    const meta: CatalogMeta = {
      version: snapshot.version,
      syncedAt: snapshot.syncedAt,
      latestUpdatedAt: snapshot.latestUpdatedAt,
      bookCount: await books.count(),
      authorCount: await authors.count(),
    };
    await tx.objectStore('meta').put(meta, metaKey);
    await tx.done;
    return meta;
  });
}

export async function getCatalogMeta(): Promise<CatalogMeta | undefined> {
  return withCatalog(async (db) => (await db.get('meta', metaKey)) as CatalogMeta | undefined);
}

// Fetches a delta when a watermark is stored and the whole catalogue when not.
// Nothing is written unless the response arrived and was understood.
export async function refreshCatalog(client: Pick<ApiClient, 'GET'> = getApiClient()): Promise<CatalogMeta> {
  const current = await getCatalogMeta();
  const since = current?.latestUpdatedAt;

  const { data, response } = await client.GET('/api/catalog-snapshot', {
    params: { query: since ? { since } : {} },
  });
  if (!response.ok || !data) {
    throw new Error(`The catalogue could not be fetched (the server answered ${response.status}).`);
  }
  return applySnapshot(data, { delta: since !== undefined });
}
