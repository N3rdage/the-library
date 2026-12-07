import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import ShelfOrderPage from './ShelfOrderPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const view = {
  totalBooks: 3,
  booksWithSeveralGenres: 1,
  groups: [
    {
      genre: 'Fiction',
      books: [
        { bookId: 7, title: 'Guards! Guards!', shelvedAs: 'Pratchett, Terry', seriesName: 'Discworld', seriesOrderLabel: '8', firstPublishedYear: 1989, alsoIn: ['Fantasy'] },
        { bookId: 8, title: 'Emma', shelvedAs: null, seriesName: null, seriesOrderLabel: null, firstPublishedYear: null, alsoIn: [] },
      ],
    },
    {
      genre: 'Unsorted',
      books: [{ bookId: 9, title: 'Odd Book', shelvedAs: 'Smith, Ann', seriesName: null, seriesOrderLabel: null, firstPublishedYear: 2001, alsoIn: [] }],
    },
  ],
};

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

async function mountPage(GET: ReturnType<typeof vi.fn>) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/shelf-order', name: 'shelf-order', component: ShelfOrderPage },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/shelf-order');
  const page = mount(ShelfOrderPage, { props: { client: { GET } as unknown as ApiClient }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return { page, router };
}

describe('ShelfOrderPage', () => {
  it('shows the explanatory lines with the counts', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(200, view)));

    expect(page.get('[data-test="help-groups"]').text()).toContain('(1 of 3 books, marked "also")');
    expect(page.get('[data-test="help-order"]').text()).toContain('author surname, then series and number');
  });

  it('lists each genre with its count and its books in order', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(200, view)));

    const groups = page.findAll('[data-test="group"]');
    expect(groups.map((group) => group.get('h2').text())).toEqual(['Fiction (2)', 'Unsorted (1)']);
    const books = groups[0]!.findAll('[data-test="book"]');
    expect(books[0]!.text()).toBe('Pratchett, Terry — Guards! Guards! (Discworld #8, 1989) also Fantasy');
    expect(books[1]!.text()).toBe('Emma');
  });

  it('links each title to the book detail page', async () => {
    const { page, router } = await mountPage(vi.fn().mockResolvedValue(answer(200, view)));

    const link = page.get('[data-test="book"] a');

    expect(link.text()).toBe('Guards! Guards!');
    expect(link.attributes('href')).toBe(router.resolve({ name: 'book-detail', params: { id: 7 } }).href);
  });

  it('says so when there are no books', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(200, { totalBooks: 0, booksWithSeveralGenres: 0, groups: [] })));

    expect(page.get('[data-test="empty"]').text()).toBe('No books yet.');
    expect(page.find('[data-test="group"]').exists()).toBe(false);
  });

  it('shows a loading indicator until the list arrives', async () => {
    const router = createRouter({ history: createMemoryHistory('/app/'), routes: [{ path: '/', component: ShelfOrderPage }] });
    const GET = vi.fn().mockReturnValue(new Promise(() => undefined));
    const page = mount(ShelfOrderPage, { props: { client: { GET } as unknown as ApiClient }, global: { plugins: [router, createBookcaseVuetify()] } });
    await flushPromises();

    expect(page.find('[data-test="loading"]').exists()).toBe(true);
  });

  it('shows an error when the server refuses', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(500)));

    expect(page.get('[data-test="error"]').text()).toBe('Could not load the shelf order. The server answered 500.');
  });

  it('shows an error when the request fails', async () => {
    const { page } = await mountPage(vi.fn().mockRejectedValue(new Error('offline')));

    expect(page.get('[data-test="error"]').text()).toContain('Check your connection');
  });
});
