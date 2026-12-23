import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import CollectionReconPage from './CollectionReconPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const row = (id: number, title: string, state: string, workCount = 3) =>
  ({ id, title, authorName: 'Neil Gaiman', coverUrl: null, workCount, state });

const both = {
  books: [row(1, 'Alpha', 'Suspected'), row(2, 'Beta', 'NotVerified', 1)],
  suspectedCount: 1,
  notVerifiedCount: 1,
};

const batch = (checkedCount: number, flaggedCount: number, lastBookId: number, hasMore: boolean) =>
  answer(200, { checkedCount, flaggedCount, lastBookId, hasMore });

function serve(first: unknown = both, ...next: unknown[]) {
  const get = vi.fn();
  get.mockResolvedValueOnce(answer(200, first));
  for (const n of next) get.mockResolvedValueOnce(answer(200, n));
  get.mockResolvedValue(answer(200, next.at(-1) ?? first));
  const put = vi.fn().mockResolvedValue(answer(204));
  const post = vi.fn();
  return { get, put, post, client: { GET: get, PUT: put, POST: post } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/recon/collections', name: 'collection-recon', component: CollectionReconPage },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/recon/collections');
  const page = mount(CollectionReconPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return { page, router };
}

describe('CollectionReconPage', () => {
  it('lists the rows with counts, author line, work count and a label for each state', async () => {
    const { page } = await mountPage(serve().client);

    expect(page.get('[data-test="counts"]').text()).toBe('1 suspected, 1 not verified');
    const rows = page.findAll('[data-test="row"]');
    const text = (i: number, key: string) => rows.at(i)?.get(`[data-test="${key}"]`).text();
    expect(rows.map((r) => r.get('[data-test="title"]').text())).toEqual(['Alpha', 'Beta']);
    expect(text(0, 'author')).toBe('Neil Gaiman');
    expect(text(0, 'work-count')).toBe('3 works');
    expect(text(1, 'work-count')).toBe('1 work');
    expect(text(0, 'state-chip')).toBe('Suspected collection');
    expect(text(1, 'state-chip')).toBe('Not verified');
  });

  it('links each row to its book, and Add works opens the book with the dialog flag', async () => {
    const { page } = await mountPage(serve().client);

    const first = page.get('[data-test="row"]');
    expect(first.get('[data-test="title"]').attributes('href')).toBe('/app/books/1');
    expect(first.get('[data-test="add-works"]').attributes('href')).toBe('/app/books/1?addWork=1');
  });

  it('asks the API for the chosen state', async () => {
    const { get, client } = serve(both, { books: [row(2, 'Beta', 'NotVerified')], suspectedCount: 1, notVerifiedCount: 1 });
    const { page } = await mountPage(client);
    expect(get).toHaveBeenLastCalledWith('/api/recon/collections', { params: { query: {} } });

    await page.get('[data-filter="NotVerified"]').trigger('click');
    await flushPromises();

    expect(get).toHaveBeenLastCalledWith('/api/recon/collections', { params: { query: { state: 'NotVerified' } } });
    expect(page.findAll('[data-test="row"]')).toHaveLength(1);
  });

  it('says so when nothing is left', async () => {
    const { page } = await mountPage(serve({ books: [], suspectedCount: 0, notVerifiedCount: 0 }).client);

    expect(page.get('[data-test="empty"]').text()).toBe('Nothing is left to check.');
  });

  it('shows a failure', async () => {
    const get = vi.fn().mockResolvedValue(answer(500, {}));
    const { page } = await mountPage({ GET: get } as unknown as ApiClient);

    expect(page.get('[data-test="failed"]').text()).toContain('500');
  });

  it('sends a choice and then refetches, so a settled book leaves the list', async () => {
    const after = { books: [row(2, 'Beta', 'NotVerified')], suspectedCount: 0, notVerifiedCount: 1 };
    const { get, put, client } = serve(both, after);
    const { page } = await mountPage(client);

    await page.get('[data-test="row"]').get('[data-choice="NotACollection"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: 1 } },
      body: { state: 'NotACollection' },
    });
    expect(get).toHaveBeenCalledTimes(2);
    expect(page.findAll('[data-test="row"]')).toHaveLength(1);
    expect(page.get('[data-test="counts"]').text()).toBe('0 suspected, 1 not verified');
  });

  it('flags batch by batch, shows progress and reloads the list', async () => {
    const { get, post, client } = serve();
    post.mockResolvedValueOnce(batch(50, 2, 50, true)).mockResolvedValueOnce(batch(20, 1, 70, false));
    const { page } = await mountPage(client);
    vi.useFakeTimers();
    try {
      await page.get('[data-test="flag-start"]').trigger('click');
      await vi.advanceTimersByTimeAsync(5000);
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/recon/collections/flag', { body: { afterId: null } });
      expect(post).toHaveBeenLastCalledWith('/api/recon/collections/flag', { body: { afterId: 50 } });
      expect(page.get('[data-test="flag-progress"]').text()).toContain('Checked 70 books, flagged 3.');
      expect(get).toHaveBeenCalledTimes(2);
      expect(page.find('[data-test="flag-stop"]').exists()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('says so when a batch fails, and still reloads', async () => {
    const { get, post, client } = serve();
    post.mockResolvedValueOnce(answer(503, {}));
    const { page } = await mountPage(client);

    await page.get('[data-test="flag-start"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="flag-error"]').text()).toBe('No AI provider is set up.');
    expect(get).toHaveBeenCalledTimes(2);
  });

  it('stops after the batch in flight when Stop is pressed', async () => {
    const { post, client } = serve();
    let finishBatch: (value: unknown) => void = () => {};
    post.mockReturnValue(new Promise((resolve) => (finishBatch = resolve)));
    const { page } = await mountPage(client);

    await page.get('[data-test="flag-start"]').trigger('click');
    await page.get('[data-test="flag-stop"]').trigger('click');
    finishBatch(batch(10, 0, 10, true));
    await flushPromises();

    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
    expect(page.find('[data-test="flag-stop"]').exists()).toBe(false);
  });
});
