import { describe, expect, it } from 'vitest';
import { createMemoryHistory } from 'vue-router';
import { createBookcaseRouter } from './router';

async function resolve(url: string) {
  const router = createBookcaseRouter(createMemoryHistory('/'));
  await router.push(url);
  return router.currentRoute.value;
}

describe('the Blazor app addresses', () => {
  it('sends /books to the Library, keeping the filters both pages read and dropping the rest', async () => {
    const route = await resolve('/books?q=dune&group=Genre&genre=4&status=Read&author=Herbert&page=2&removed=true&x=1');

    expect(route.name).toBe('library');
    expect(route.query).toEqual({ q: 'dune', group: 'Genre', genre: '4', status: 'Read', author: 'Herbert', page: '2', removed: 'true' });
  });

  it('sends /books/add to Add, with no query', async () => {
    const route = await resolve('/books/add?x=1');

    expect(route.name).toBe('add');
    expect(route.query).toEqual({});
  });

  it('sends /shopping to the Wishlist, with no query', async () => {
    const route = await resolve('/shopping?x=1');

    expect(route.name).toBe('wishlist');
    expect(route.query).toEqual({});
  });

  it('leaves the book detail and bulk add pages under /books/ alone', async () => {
    const detail = await resolve('/books/7');
    expect(detail.name).toBe('book-detail');
    expect(detail.params).toEqual({ id: '7' });

    expect((await resolve('/books/bulk-add')).name).toBe('bulk-add');
  });
});

describe('the series addresses', () => {
  it('reads a series at /series/:id and edits it at /series/:id/edit', async () => {
    const reading = await resolve('/series/7');
    expect(reading.name).toBe('series-page');
    expect(reading.params).toEqual({ id: '7' });

    const editing = await resolve('/series/7/edit');
    expect(editing.name).toBe('series-edit');
    expect(editing.params).toEqual({ id: '7' });
  });

  it('keeps /series/new and /series/add-set apart from a series id', async () => {
    expect((await resolve('/series/new')).name).toBe('series-new');
    expect((await resolve('/series/add-set')).name).toBe('series-add-set');
  });
});
