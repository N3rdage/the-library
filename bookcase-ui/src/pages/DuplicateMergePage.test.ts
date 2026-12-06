import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import DuplicateMergePage from './DuplicateMergePage.vue';
import DuplicatesPage from './DuplicatesPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const author = (id: number, name: string) => ({
  id, name, canonicalAuthorId: null, canonicalName: null, workCount: 2, aliasCount: 1, sampleWorkTitles: ['It'], coverArtUrl: null,
});

async function mountPage(client: ApiClient, kind: 'author' | 'work' | 'edition' = 'author') {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/duplicates', name: 'duplicates', component: { render: () => null } },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/duplicates');
  const page = mount(DuplicateMergePage, {
    props: { kind, idA: 1, idB: 2, client },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { page, router };
}

function serve(preview: unknown, merge = vi.fn()) {
  const get = vi.fn().mockResolvedValue(answer(200, preview));
  return { get, merge, client: { GET: get, POST: merge } as unknown as ApiClient };
}

describe('DuplicateMergePage', () => {
  it('asks for the preview of the pair and shows both cards with Merge disabled until a winner is picked', async () => {
    const { get, client } = serve({ lower: author(1, 'Doug'), higher: author(2, 'Douglas'), incompatibilityReason: null });
    const { page } = await mountPage(client);

    expect(get).toHaveBeenCalledWith('/api/duplicates/authors/merge-preview', { params: { query: { idA: 1, idB: 2 } } });
    expect(page.findAll('[data-test="card"]')).toHaveLength(2);
    expect(page.text()).toContain('Make Douglas the winner');
    expect(page.get('[data-test="merge"]').attributes('disabled')).toBeDefined();
  });

  it('shows the incompatibility instead of the cards', async () => {
    const { client } = serve({ lower: author(1, 'A'), higher: author(2, 'B'), incompatibilityReason: 'Both are aliases.' });
    const { page } = await mountPage(client);

    expect(page.get('[data-test="incompatible"]').text()).toContain('Both are aliases.');
    expect(page.find('[data-test="card"]').exists()).toBe(false);
  });

  it('says so when a side is gone', async () => {
    const { client } = serve({ lower: null, higher: author(2, 'B'), incompatibilityReason: null });
    const { page } = await mountPage(client);

    expect(page.get('[data-test="failed"]').text()).toContain('One or both Authors could not be loaded');
  });

  it('merges the chosen winner and returns to the duplicates list with the result in the query', async () => {
    const merge = vi.fn().mockResolvedValue(answer(200, {
      success: true, errorMessage: null, worksReassigned: 2, aliasesReassigned: 1, winnerPromotedToCanonical: true, winnerName: 'Douglas', loserName: 'Doug',
    }));
    const { client } = serve({ lower: author(1, 'Doug'), higher: author(2, 'Douglas'), incompatibilityReason: null }, merge);
    const { page, router } = await mountPage(client);

    await page.findAll('input[type="radio"]')[1]!.setValue(true);
    expect(page.get('[data-test="summary"]').text()).toContain('Winner: Douglas');
    await page.get('[data-test="merge"]').trigger('click');
    await flushPromises();

    expect(merge).toHaveBeenCalledWith('/api/duplicates/authors/merge', { body: { winnerId: 2, loserId: 1 } });
    expect(router.currentRoute.value.fullPath).toBe(
      '/duplicates?mergedAuthorWinner=Douglas&mergedAuthorLoser=Doug&worksReassigned=2&aliasesReassigned=1&promoted=1',
    );
  });

  it('shows a refused merge and stays put', async () => {
    const merge = vi.fn().mockResolvedValue(answer(409, { detail: 'Already merged.' }));
    const { client } = serve({ lower: author(1, 'Doug'), higher: author(2, 'Douglas'), incompatibilityReason: null }, merge);
    const { page, router } = await mountPage(client);

    await page.findAll('input[type="radio"]')[0]!.setValue(true);
    await page.get('[data-test="merge"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('Already merged.');
    expect(router.currentRoute.value.path).toBe('/duplicates');
    expect(router.currentRoute.value.query).toEqual({});
  });

  it('shows the edition book link and the enrichment hints', async () => {
    const edition = (id: number, extra: Record<string, unknown> = {}) => ({
      id, isbn: null, format: 'Hardcover', publisherName: null, datePrinted: null, datePrintedPrecision: 'Day',
      copyCount: 1, bookId: 5, bookTitle: 'Dune', coverArtUrl: null, ...extra,
    });
    const { client } = serve({ lower: edition(1), higher: edition(2, { isbn: '978' }), incompatibilityReason: null });
    const { page } = await mountPage(client, 'edition');

    expect(page.findAll('[data-test="book-link"]')[0]!.text()).toBe('Dune');
    await page.findAll('input[type="radio"]')[0]!.setValue(true);
    expect(page.get('[data-test="hints"]').text()).toContain('ISBN 978');
  });
});

describe('the success line on /duplicates', () => {
  it('opens the merged entity tab with the merge worded', async () => {
    const router = createRouter({ history: createMemoryHistory('/app/'), routes: [{ path: '/duplicates', component: DuplicatesPage }] });
    await router.push('/duplicates?mergedWorkWinner=W&mergedWorkLoser=L&booksReassigned=1&booksAlreadyShared=0&fieldsAutoFilled=0');
    const get = vi.fn().mockResolvedValue(answer(200, { authors: [], works: [], books: [], editions: [] }));
    const page = mount(DuplicatesPage, { props: { client: { GET: get } as unknown as ApiClient }, global: { plugins: [router, createBookcaseVuetify()] } });
    await flushPromises();

    expect(page.get('[data-test="notice"]').text()).toContain('Merged "L" into "W" — 1 book reassigned.');
    expect(page.get('[data-test="empty"]').text()).toBe('No duplicate works detected.');
  });
});
