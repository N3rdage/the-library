import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import {
  applySnapshot,
  catalogDatabaseName,
  findBooksByAuthor,
  searchAuthors,
  searchBooksByTitle,
  type CatalogSnapshot,
} from './catalogStore';

type Book = CatalogSnapshot['books'][number];

function book(id: number, title: string, credits: Array<[string, string]>): Book {
  return {
    id,
    title,
    primaryAuthor: credits[0]?.[0] ?? '',
    allAuthors: credits.map(([name, role]) => ({ name, role })),
    status: 'Unread',
    rating: 0,
    isbns: [],
    seriesId: null,
    seriesOrder: null,
  };
}

const catalogue: CatalogSnapshot = {
  version: 'abc',
  syncedAt: '2026-06-01T10:00:00Z',
  latestUpdatedAt: '2026-05-31T09:00:00Z',
  deletedIds: [],
  series: [],
  authors: [
    { id: 1, name: 'Stephen King', canonicalId: 1, bookCount: 3 },
    { id: 2, name: 'Richard Bachman', canonicalId: 1, bookCount: 1 },
    { id: 3, name: 'Kingsley Amis', canonicalId: 3, bookCount: 1 },
    { id: 4, name: 'Jane Austen', canonicalId: 4, bookCount: 1 },
  ],
  books: [
    book(1, 'the Shining', [['Stephen King', 'Author']]),
    book(2, 'Misery', [['Stephen King', 'Author']]),
    book(3, 'Rage', [['Richard Bachman', 'Author']]),
    book(4, 'Lucky Jim', [['Kingsley Amis', 'Author']]),
    book(5, 'Emma', [['Jane Austen', 'Author']]),
    book(6, 'Kings of the Wyld', [['Someone Else', 'Illustrator'], ['Stephen King', 'Introduction']]),
  ],
};

beforeEach(async () => {
  await applySnapshot(catalogue, { delta: false });
});

afterEach(async () => {
  await deleteDB(catalogDatabaseName);
});

describe('searchAuthors', () => {
  it('matches part of a name, ignoring case and surrounding spaces, sorted by name', async () => {
    const names = (await searchAuthors('  KING ')).map((author) => author.name);

    expect(names).toEqual(['Kingsley Amis', 'Stephen King']);
  });

  it('resolves a pen name to the canonical author', async () => {
    const found = await searchAuthors('Bachman');

    expect(found).toEqual([{ id: 1, name: 'Stephen King', canonicalId: 1, bookCount: 3 }]);
  });

  it('returns nothing for an empty query or no match', async () => {
    expect(await searchAuthors('   ')).toEqual([]);
    expect(await searchAuthors('zzz')).toEqual([]);
  });

  it('caps the result', async () => {
    const many: CatalogSnapshot = {
      ...catalogue,
      authors: Array.from({ length: 30 }, (_, index) => ({ id: index + 1, name: `Writer ${index}`, canonicalId: index + 1, bookCount: 0 })),
    };
    await applySnapshot(many, { delta: false });

    expect(await searchAuthors('writer')).toHaveLength(20);
  });
});

describe('findBooksByAuthor', () => {
  it('lists the canonical author books including those credited to an alias, in any role, by title', async () => {
    const titles = (await findBooksByAuthor(1)).map((entry) => entry.title);

    expect(titles).toEqual(['Kings of the Wyld', 'Misery', 'Rage', 'the Shining']);
  });

  it('lists nothing for an unknown author', async () => {
    expect(await findBooksByAuthor(99)).toEqual([]);
  });
});

describe('searchBooksByTitle', () => {
  it('matches part of a title ignoring case, sorted by title', async () => {
    const titles = (await searchBooksByTitle(' S')).map((entry) => entry.title);

    expect(titles).toEqual(['Kings of the Wyld', 'Misery', 'the Shining']);
  });

  it('returns nothing for an empty query', async () => {
    expect(await searchBooksByTitle('  ')).toEqual([]);
  });

  it('caps the result', async () => {
    const many: CatalogSnapshot = {
      ...catalogue,
      books: Array.from({ length: 30 }, (_, index) => book(index + 1, `Volume ${index}`, [['Someone', 'Author']])),
    };
    await applySnapshot(many, { delta: false });

    expect(await searchBooksByTitle('volume')).toHaveLength(20);
  });
});
