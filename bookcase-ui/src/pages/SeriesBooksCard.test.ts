import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import SeriesBooksCard from './SeriesBooksCard.vue';
import SeriesEditPage from './SeriesEditPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';
import type { SeriesBook } from './seriesBooks';

// Registered before the auto-unmount, so it runs after it: after hooks run in
// reverse order, and an open menu still reads the stubbed globals as it unmounts.
afterEach(() => {
  vi.unstubAllGlobals();
});
enableAutoUnmount(afterEach);

type Mock = ReturnType<typeof vi.fn>;

const row = (id: number, title: string, seriesOrder: number | null, seriesOrderDisplay: string | null = null): SeriesBook => ({
  id,
  title,
  author: `Author ${id}`,
  seriesOrder,
  seriesOrderDisplay,
});

const initial = [row(3, 'Third', null), row(2, 'Second', 2, '2A'), row(1, 'First', 1)];

function answer(status: number, data?: unknown, error?: unknown) {
  const response = new Response(null, { status });
  return status >= 200 && status < 300 ? { data, response } : { error, response };
}

function makeRouter() {
  return createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/series', component: { render: () => null } },
      { path: '/series/new', component: { render: () => null } },
      { path: '/series/add-set', component: { render: () => null } },
      { path: '/series/:id', component: { render: () => null } },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
}

async function mountCard(
  calls: { get?: Mock; post?: Mock; put?: Mock; del?: Mock } = {},
  initialBooks: SeriesBook[] = initial,
) {
  // jsdom has no visualViewport or ResizeObserver, which a Vuetify menu reads when it opens and closes.
  vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  const router = makeRouter();
  await router.push('/series/5');
  const client = { GET: calls.get, POST: calls.post, PUT: calls.put, DELETE: calls.del } as unknown as ApiClient;
  const card = mount(SeriesBooksCard, {
    props: { client, seriesId: 5, initialBooks },
    attachTo: document.body,
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return card;
}

function at<T>(items: T[], index: number): T {
  const item = items[index];
  if (item === undefined) throw new Error(`No item at ${index}`);
  return item;
}

const nth = (card: ReturnType<typeof mount>, selector: string, index: number) => at(card.findAll(selector), index);

// Vuetify teleports a menu's list to the body, so it is found there, not in the wrapper.
const overlay = (test: string) => document.body.querySelector<HTMLElement>(`[data-test="${test}"]`);

async function removeFromMenu(card: ReturnType<typeof mount>, index: number) {
  await nth(card, '[data-test="row-menu"]', index).trigger('click');
  await flushPromises();
  overlay('remove')?.click();
  await flushPromises();
}

const titles =(card: ReturnType<typeof mount>) => card.findAll('[data-test="title"]').map((t) => t.text());

async function openSearch(card: ReturnType<typeof mount>, results: unknown[]) {
  await card.get('[data-test="toggle-add"]').trigger('click');
  await card.get('[data-test="search"] input').setValue('dune');
  await card.get('[data-test="search-button"]').trigger('click');
  await flushPromises();
  return results;
}

const candidates = [
  { id: 8, title: 'Eight', author: 'Au 8', currentSeriesId: null },
  { id: 9, title: 'Nine', author: 'Au 9', currentSeriesId: 77 },
];

describe('SeriesBooksCard', () => {
  it('shows the first 30 rows of a long set and the rest on request', async () => {
    const many = Array.from({ length: 180 }, (_, i) => row(i + 1, `Volume ${i + 1}`, i + 1));
    const card = await mountCard({}, many);

    expect(card.findAll('[data-test="row"]')).toHaveLength(30);
    expect(card.get('[data-test="show-all"]').text()).toBe('Show all 180 books');
    await card.get('[data-test="show-all"]').trigger('click');

    expect(card.findAll('[data-test="row"]')).toHaveLength(180);
    expect(card.find('[data-test="show-all"]').exists()).toBe(false);
  });

  it('shows every row of a short series with no fold', async () => {
    const card = await mountCard();

    expect(card.find('[data-test="show-all"]').exists()).toBe(false);
  });

  it('links to Add a set for this series', async () => {
    const card = await mountCard();

    expect(card.get('[data-test="add-set"]').attributes('href')).toBe('/app/series/add-set?seriesId=5');
  });

  it('lists the books by order, null order last, with count, author and a link to the book', async () => {
    const card = await mountCard();

    expect(card.get('.v-card-title').text()).toContain('Books in this series (3)');
    expect(titles(card)).toEqual(['First', 'Second', 'Third']);
    expect(card.findAll('[data-test="author"]').map((a) => a.text())).toEqual(['Author 1', 'Author 2', 'Author 3']);
    expect(card.findAll('[data-test="order"]').map((i) => (i.element as HTMLInputElement).value)).toEqual(['1', '2A', '']);
    expect(card.get('[data-test="title"]').attributes('href')).toContain('/books/1');
  });

  it('keeps the row menu in a narrow right-hand column and titles as plain palette links', async () => {
    const card = await mountCard();

    expect(card.get('[data-test="actions-column"]').classes()).toContain('series-books__actions');
    expect(card.get('[data-test="row-menu"]').element.closest('td')?.classList).toContain('series-books__actions');
    // base.css colours every <a> with no v- class in the palette's leather.
    expect(card.get('[data-test="title"]').classes().some((c) => c.startsWith('v-'))).toBe(false);
  });

  it('shows the empty text with no books', async () => {
    const router = makeRouter();
    await router.push('/series/5');
    const card = mount(SeriesBooksCard, {
      props: { client: {} as ApiClient, seriesId: 5, initialBooks: [] },
      global: { plugins: [router, createBookcaseVuetify()] },
    });
    await flushPromises();
    expect(card.get('[data-test="empty"]').text()).toBe('No books in this series yet.');
  });

  it('searches on Enter, badges a book in another series and adds a book, disabling Add while in flight', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, candidates));
    let finish: (v: unknown) => void = () => undefined;
    const post = vi.fn().mockReturnValue(new Promise((resolve) => (finish = resolve)));
    const card = await mountCard({ get, post });

    expect(card.get('[data-test="toggle-add"]').text()).toBe('Add book');
    await card.get('[data-test="toggle-add"]').trigger('click');
    expect(card.get('[data-test="toggle-add"]').text()).toBe('Cancel');
    await card.get('[data-test="search"] input').setValue('dune');
    await card.get('[data-test="search"] input').trigger('keydown', { key: 'Enter' });
    await flushPromises();

    expect(get).toHaveBeenCalledWith('/api/series/{seriesId}/book-candidates', {
      params: { path: { seriesId: 5 }, query: { q: 'dune' } },
    });
    const found = card.findAll('[data-test="result"]');
    expect(found).toHaveLength(2);
    expect(at(found, 0).find('[data-test="in-series"]').exists()).toBe(false);
    expect(at(found, 1).get('[data-test="in-series"]').text()).toBe('Already in a series');

    await at(found, 0).get('[data-test="add"]').trigger('click');
    await flushPromises();
    for (const add of card.findAll('[data-test="add"]')) expect(add.attributes('disabled')).toBeDefined();
    expect(post).toHaveBeenCalledTimes(1);

    finish(answer(200, { id: 8, title: 'Eight', author: 'Au 8', seriesOrder: 4, seriesOrderDisplay: null }));
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/series/{seriesId}/books/{bookId}', { params: { path: { seriesId: 5, bookId: 8 } } });
    expect(titles(card)).toEqual(['First', 'Second', 'Eight', 'Third']);
    expect(card.findAll('[data-test="result"]')).toHaveLength(1);
    expect(card.get('.v-card-title').text()).toContain('(4)');
    expect(card.get('[data-test="add"]').attributes('disabled')).toBeUndefined();
  });

  it('searches with the Search button and shows a failure', async () => {
    const get = vi.fn().mockResolvedValue(answer(500));
    const card = await mountCard({ get });
    await openSearch(card, []);

    expect(card.get('[data-test="books-error"]').text()).toBe('Could not search for books. The server answered 500.');
  });

  it('shows the problem text when adding fails', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, candidates));
    const post = vi.fn().mockResolvedValue(answer(404, undefined, { title: 'Not found', detail: 'That book was not found.' }));
    const card = await mountCard({ get, post });
    await openSearch(card, []);
    await card.get('[data-test="add"]').trigger('click');
    await flushPromises();

    expect(card.get('[data-test="books-error"]').text()).toContain('That book was not found.');
    expect(card.findAll('[data-test="result"]')).toHaveLength(2);
  });

  it('saves an order on change and re-sorts with the returned label', async () => {
    const put = vi.fn().mockResolvedValue(answer(200, { order: 1, display: '1.5' }));
    const card = await mountCard({ put });

    const box = nth(card, '[data-test="order"]', 1);
    await box.setValue('1.5');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/series/{seriesId}/books/{bookId}/order', {
      params: { path: { seriesId: 5, bookId: 2 } },
      body: { order: '1.5' },
    });
    expect(titles(card)).toEqual(['First', 'Second', 'Third']);
    expect(card.findAll('[data-test="order"]').map((i) => (i.element as HTMLInputElement).value)).toEqual(['1', '1.5', '']);
  });

  it('moves a book with a new whole number', async () => {
    const put = vi.fn().mockResolvedValue(answer(200, { order: 7, display: '7' }));
    const card = await mountCard({ put });

    await nth(card, '[data-test="order"]', 0).setValue('7');
    await flushPromises();

    expect(titles(card)).toEqual(['Second', 'First', 'Third']);
    expect(card.findAll('[data-test="order"]').map((i) => (i.element as HTMLInputElement).value)).toEqual(['2A', '7', '']);
  });

  it('clears an order when the box is emptied', async () => {
    const put = vi.fn().mockResolvedValue(answer(200, { order: null, display: null }));
    const card = await mountCard({ put });

    await nth(card, '[data-test="order"]', 0).setValue('');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/series/{seriesId}/books/{bookId}/order', {
      params: { path: { seriesId: 5, bookId: 1 } },
      body: { order: '' },
    });
    expect(titles(card)).toEqual(['Second', 'First', 'Third']);
    expect(card.findAll('[data-test="order"]').map((i) => (i.element as HTMLInputElement).value)).toEqual(['2A', '', '']);
  });

  it('shows the problem text on a 400 and keeps the row and its box', async () => {
    const put = vi.fn().mockResolvedValue(answer(400, undefined, { title: 'Invalid', errors: { order: ['Use a whole number from 1.'] } }));
    const card = await mountCard({ put });

    const box = nth(card, '[data-test="order"]', 0);
    await box.setValue('0');
    await flushPromises();

    expect(card.get('[data-test="books-error"]').text()).toContain('Use a whole number from 1.');
    expect(titles(card)).toEqual(['First', 'Second', 'Third']);
    expect((nth(card, '[data-test="order"]', 0).element as HTMLInputElement).value).toBe('1');
  });

  it('removes a book', async () => {
    const del = vi.fn().mockResolvedValue(answer(204));
    const card = await mountCard({ del });

    await removeFromMenu(card, 1);

    expect(del).toHaveBeenCalledWith('/api/series/{seriesId}/books/{bookId}', { params: { path: { seriesId: 5, bookId: 2 } } });
    expect(titles(card)).toEqual(['First', 'Third']);
    expect(card.get('.v-card-title').text()).toContain('(2)');
    expect(card.emitted('count')).toEqual([[2]]);
  });

  it('labels each row menu button with its book and offers Remove from series', async () => {
    const card = await mountCard();

    expect(card.findAll('[data-test="row-menu"]').map((b) => b.attributes('aria-label'))).toEqual([
      'Actions for First',
      'Actions for Second',
      'Actions for Third',
    ]);
    expect(overlay('remove')).toBeNull();
    await nth(card, '[data-test="row-menu"]', 0).trigger('click');
    await flushPromises();
    expect(overlay('remove')?.textContent).toContain('Remove from series');
  });

  it('puts the author under the title for a phone and keeps the Author column for wide screens', async () => {
    const card = await mountCard();

    expect(card.findAll('[data-test="byline"]').map((a) => a.text())).toEqual(['Author 1', 'Author 2', 'Author 3']);
    expect(card.findAll('[data-test="author"]')).toHaveLength(3);
    expect(card.get('thead th.series-books__authorcol').text()).toBe('Author');
  });

  it('keeps the row and shows an error when the remove call cannot reach the server', async () => {
    const del = vi.fn().mockRejectedValue(new Error('offline'));
    const card = await mountCard({ del });

    await removeFromMenu(card, 0);

    expect(card.get('[data-test="books-error"]').text()).toBe('Could not remove the book. Check your connection and try again.');
    expect(titles(card)).toHaveLength(3);
  });

  it('opens the series order help dialog', async () => {
    vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
    const card = await mountCard();

    await card.get('[data-test="help"]').trigger('click');
    await flushPromises();

    const dialog = document.body.querySelector('[data-test="help-dialog"]');
    expect(dialog?.textContent).toContain('The # box on each book is its position in the series.');
    expect(dialog?.textContent).toContain('a label with no leading number, such as II');
  });
});

describe('SeriesEditPage books card', () => {
  async function mountPage(id: string | undefined, get?: Mock) {
    const router = makeRouter();
    await router.push(id === undefined ? '/series/new' : `/series/${id}`);
    const client = { GET: get } as unknown as ApiClient;
    const page = mount(SeriesEditPage, { props: { id, client }, global: { plugins: [router, createBookcaseVuetify()] } });
    await flushPromises();
    return page;
  }

  it('shows no card on /series/new', async () => {
    const page = await mountPage(undefined);
    expect(page.find('[data-test="books-card"]').exists()).toBe(false);
  });

  it('shows the card with the loaded books on an existing series', async () => {
    const get = vi.fn().mockResolvedValue(
      answer(200, {
        id: 5,
        name: 'Foundation',
        author: null,
        type: 'Series',
        expectedCount: null,
        description: null,
        books: [{ id: 1, title: 'First', author: 'A', seriesOrder: 1, seriesOrderDisplay: null }],
      }),
    );
    const page = await mountPage('5', get);

    expect(page.get('[data-test="books-card"]').text()).toContain('Books in this series (1)');
    expect(get).toHaveBeenCalledTimes(1);
  });
});
