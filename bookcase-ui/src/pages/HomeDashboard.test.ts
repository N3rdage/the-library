import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, RouterLinkStub } from '@vue/test-utils';
import HomeDashboard from './HomeDashboard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const dashboard = {
  totalBooks: 42,
  totalAuthors: 7,
  topAuthors: [
    { canonicalAuthorId: 3, author: 'Stephen King', count: 12 },
    { canonicalAuthorId: 5, author: 'Iain Banks', count: 6 },
  ],
  topGenres: [
    { genre: 'Horror', count: 9 },
    { genre: 'Science fiction', count: 3 },
  ],
};

function ok(data: unknown) {
  return { data, response: new Response(null, { status: 200 }) };
}

function clientAnswering(result: unknown) {
  return { GET: vi.fn().mockResolvedValue(result) } as unknown as ApiClient;
}

async function mountWith(client: ApiClient) {
  const page = mount(HomeDashboard, {
    props: { client },
    global: { plugins: [createBookcaseVuetify()], stubs: { RouterLink: RouterLinkStub } },
  });
  await flushPromises();
  return page;
}

function barValues(rows: { get: (selector: string) => { attributes: (name: string) => string | undefined } }[]) {
  return rows.map((r) => Number(r.get('[role="progressbar"]').attributes('aria-valuenow')));
}

describe('HomeDashboard', () => {
  it('shows the two totals', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('[data-test="total-books"]').text()).toBe('Books in collection42');
    expect(page.get('[data-test="total-authors"]').text()).toBe('Unique authors7');
  });

  it('lists the top authors with a link to each author page and bars scaled to the longest', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('#top-authors-heading').text()).toBe('Top 10 authors');
    const rows = page.findAll('[data-test="top-author"]');
    expect(rows.map((r) => r.text())).toEqual(['Stephen King12', 'Iain Banks6']);
    const authorLinks = page.findAllComponents(RouterLinkStub)
      .map((l) => l.props('to'))
      .filter((to) => typeof to === 'object' && to.name === 'author-detail');
    expect(authorLinks).toEqual([
      { name: 'author-detail', params: { id: '3' } },
      { name: 'author-detail', params: { id: '5' } },
    ]);
    expect(barValues(rows)).toEqual([100, 50]);
  });

  it('lists the top genres with bars scaled to the longest', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('#top-genres-heading').text()).toBe('Top 10 genres');
    const rows = page.findAll('[data-test="top-genre"]');
    expect(rows.map((r) => r.text())).toEqual(['Horror9', 'Science fiction3']);
    const [first, second] = barValues(rows);
    expect(first).toBe(100);
    expect(second).toBeCloseTo(33.33, 1);
  });

  it('says so when there are no books or genres yet', async () => {
    const page = await mountWith(clientAnswering(ok({ totalBooks: 0, totalAuthors: 0, topAuthors: [], topGenres: [] })));

    expect(page.get('[data-test="authors-empty"]').text()).toBe('No books yet. Add one to see your top authors.');
    expect(page.get('[data-test="genres-empty"]').text()).toBe('No genres recorded yet.');
  });

  it('shows the status when the server refuses', async () => {
    const page = await mountWith(clientAnswering({ error: {}, response: new Response(null, { status: 500 }) }));

    expect(page.get('[data-test="dashboard-failed"]').text()).toContain('The server answered 500.');
  });

  it('shows a connection message when the request fails', async () => {
    const client = { GET: vi.fn().mockRejectedValue(new Error('offline')) } as unknown as ApiClient;

    const page = await mountWith(client);

    expect(page.get('[data-test="dashboard-failed"]').text()).toContain('Could not reach the server');
  });
});
