import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import SeriesPage from './SeriesPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

type Mock = ReturnType<typeof vi.fn>;

function pageBook(id: number, order: number | null, extra: Record<string, unknown> = {}) {
  return {
    id,
    title: `Tale ${id}`,
    subtitle: null,
    author: 'Ada Example',
    seriesOrder: order,
    seriesOrderDisplay: null,
    coverUrl: null,
    year: null,
    formats: [],
    illustrators: [],
    ...extra,
  };
}

const full = {
  id: 5,
  name: 'The Lantern Cycle',
  author: 'Ada Example',
  type: 'Series',
  expectedCount: 6,
  description: 'First paragraph.\n\nSecond paragraph.',
  ownedCount: 3,
  missingOrders: [2, 4],
  publisher: 'Harbour Press',
  firstYear: 1998,
  lastYear: 2004,
  topPeople: [{ name: 'Ada Example', bookCount: 3 }, { name: 'Ben Sample', bookCount: 1 }],
  books: [
    pageBook(13, 3, { coverUrl: 'https://covers.example/3.jpg', year: 2001, formats: ['Hardcover', 'TradePaperback'], illustrators: ['Cy Drawn', 'Di Inker'] }),
    pageBook(11, 1, { seriesOrderDisplay: '1A' }),
    pageBook(15, 5),
    pageBook(19, null),
  ],
};

const bare = {
  id: 6,
  name: 'Loose Tales',
  author: null,
  type: 'Collection',
  expectedCount: null,
  description: null,
  ownedCount: 1,
  missingOrders: [],
  publisher: null,
  firstYear: null,
  lastYear: null,
  topPeople: [],
  books: [pageBook(21, null)],
};

function answer(status: number, data?: unknown) {
  const response = new Response(null, { status });
  return status >= 200 && status < 300 ? { data, response } : { error: data, response };
}

async function mountPage(get: Mock, id = '5') {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/series', component: { render: () => null } },
      { path: '/series/:id/edit', component: { render: () => null } },
      { path: '/books/:id', component: { render: () => null } },
    ],
  });
  await router.push('/series');
  const client = { GET: get } as unknown as ApiClient;
  const page = mount(SeriesPage, { props: { id, client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

describe('SeriesPage', () => {
  it('asks the page endpoint for the series', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, full));
    await mountPage(get);

    expect(get).toHaveBeenCalledWith('/api/series/{seriesId}/page', { params: { path: { seriesId: 5 } } });
  });

  it('shows every part of the header', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, full)));

    expect(page.get('h1').text()).toBe('The Lantern Cycle');
    expect(page.get('[data-test="type"]').text()).toBe('Series');
    expect(page.get('[data-test="owned"]').text()).toContain('3 owned of 6');
    expect(page.get('[data-test="missing"]').text()).toContain('#2, #4');
    expect(page.get('[data-test="publisher"]').text()).toBe('Harbour Press');
    expect(page.get('[data-test="years"]').text()).toBe('1998–2004');
    expect(page.get('[data-test="people"]').text()).toContain('Ada Example, Ben Sample');
    const paragraphs = page.findAll('[data-test="description"] p');
    expect(paragraphs.map((p) => p.text())).toEqual(['First paragraph.', 'Second paragraph.']);
  });

  it('leaves out what is not known', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, bare)), '6');

    expect(page.get('[data-test="type"]').text()).toBe('Collection');
    expect(page.get('[data-test="owned"]').text()).toContain('1 owned');
    expect(page.get('[data-test="owned"]').text()).not.toContain(' of ');
    for (const part of ['missing', 'published', 'people', 'description']) {
      expect(page.find(`[data-test="${part}"]`).exists()).toBe(false);
    }
  });

  it('shows one year when the first and last agree', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, { ...bare, firstYear: 1990, lastYear: 1990 })), '6');

    expect(page.get('[data-test="years"]').text()).toBe('1990');
    expect(page.find('[data-test="publisher"]').exists()).toBe(false);
  });

  it('lists books in series order with a placeholder row for each missing number', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, full)));

    const items = page.findAll('[data-test="book-title"], [data-test="gap"]');
    expect(items.map((el) => el.text().replace(/\s+/g, ' ').trim())).toEqual([
      '#1A Tale 11',
      '#2 missing',
      '#3 Tale 13',
      '#4 missing',
      '#5 Tale 15',
      'Tale 19',
    ]);
    expect(page.findAll('[data-test="gap"]')).toHaveLength(2);
  });

  it('shows each book with its people, year and formats, and opens it on a tap', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, full)));

    const rows = page.findAll('[data-test="book"]');
    const second = rows.at(1);
    expect(second?.attributes('href')).toBe('/app/books/13');
    expect(second?.get('[data-test="book-people"]').text()).toBe('Ada Example');
    expect(second?.get('[data-test="book-meta"]').text()).toBe('2001 · Hardcover, Trade paperback');
    expect(rows.at(0)?.find('[data-test="book-meta"]').exists()).toBe(false);
    expect(second?.get('[data-test="book-illustrators"]').text()).toBe('illustrated by Cy Drawn, Di Inker');
    expect(rows.at(0)?.find('[data-test="book-illustrators"]').exists()).toBe(false);
  });

  it('loads covers lazily and shows a plain placeholder without one', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, full)));

    const covers = page.findAll('img[data-test="cover"]');
    expect(covers).toHaveLength(1);
    expect(covers.at(0)?.attributes('loading')).toBe('lazy');
    expect(covers.at(0)?.attributes('src')).toBe('https://covers.example/3.jpg');
    expect(page.findAll('[data-test="no-cover"]')).toHaveLength(3);
  });

  it('links Edit to the editor', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(200, full)));

    expect(page.get('[data-test="edit"]').attributes('href')).toBe('/app/series/5/edit');
  });

  it('says so, with a link back, when the series is not found', async () => {
    const page = await mountPage(vi.fn().mockResolvedValue(answer(404, {})), '99');

    expect(page.get('[data-test="not-found"]').text()).toContain('This series was not found.');
    expect(page.get('[data-test="back"]').attributes('href')).toBe('/app/series');
    expect(page.find('[data-test="header"]').exists()).toBe(false);
  });

  it('shows a failure for a server error and when the server cannot be reached', async () => {
    const failed = await mountPage(vi.fn().mockResolvedValue(answer(500, {})));
    expect(failed.get('[data-test="failed"]').text()).toContain('The server answered 500.');

    const offline = await mountPage(vi.fn().mockRejectedValue(new Error('offline')));
    expect(offline.get('[data-test="failed"]').text()).toContain('Could not reach the server');
  });
});
