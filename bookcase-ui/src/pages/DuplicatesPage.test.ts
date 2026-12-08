import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import DuplicatesPage from './DuplicatesPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const author = (id: number, name: string, extra: Record<string, unknown> = {}) =>
  ({ id, name, workCount: 1, canonicalAuthorId: null, canonicalName: null, ...extra });
const dismissal = { ignoredDuplicateId: 7, dismissedAt: '2026-03-04T10:00:00Z', note: null };

const report = {
  authors: [
    { lower: author(1, 'Doug Preston'), higher: author(2, 'Douglas Preston', { workCount: 2, canonicalAuthorId: 9, canonicalName: 'D. Preston' }), dismissed: null, matchReason: 'Same surname and initial' },
    { lower: author(3, 'A One'), higher: author(4, 'A Won'), dismissed: dismissal, matchReason: 'Old match' },
  ],
  works: [],
  books: [{
    lower: {
      id: 10, title: 'Dune', authorName: 'Frank Herbert', editionCount: 1, copyCount: 1, dateAdded: '2026-01-02T00:00:00Z',
      editions: [{
        id: 1, isbn: null, format: 'Hardcover', publisherId: null, publisherName: null, datePrinted: '2020-03-01',
        datePrintedPrecision: 'Month', editionNumber: 2, copyLabels: ['signed'],
      }],
    },
    higher: { id: 11, title: 'Dune', authorName: null, editionCount: 0, copyCount: 0, dateAdded: '2026-01-03T00:00:00Z', editions: [] },
    dismissed: null,
    matchReason: 'Same title',
  }],
  editions: [],
};

function serve(post = vi.fn().mockResolvedValue(answer(204)), del = vi.fn().mockResolvedValue(answer(204))) {
  const get = vi.fn().mockResolvedValue(answer(200, report));
  return { get, post, del, client: { GET: get, POST: post, DELETE: del } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/duplicates', name: 'duplicates', component: DuplicatesPage },
      { path: '/authors/:id(\\d+)', name: 'author-detail', component: { render: () => null } },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/duplicates');
  const page = mount(DuplicatesPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

describe('DuplicatesPage', () => {
  it('shows the four tabs with counts of active pairs', async () => {
    const page = await mountPage(serve().client);

    expect(page.findAll('[data-test="tab"]').map((t) => t.text())).toEqual(['Authors 1', 'Works 0', 'Books 1', 'Editions 0']);
  });

  it('shows an author pair with alias, work count, id and the classic merge link', async () => {
    const page = await mountPage(serve().client);

    expect(page.get('[data-test="reason"]').text()).toBe('Same surname and initial');
    const sides = page.findAll('[data-test="side"]');
    expect(sides[0]!.text()).toContain('Doug Preston');
    expect(sides[1]!.text()).toContain('alias of D. Preston');
    expect(sides[1]!.text()).toContain('2 works · id 2');
    expect(page.get('[data-test="merge-link"]').text()).toBe('Merge →');
    expect(page.get('[data-test="merge-link"]').attributes('href')).toMatch(/\/duplicates\/merge\/author\/1\/2$/);
  });

  it('says so when a tab has no pairs', async () => {
    const page = await mountPage(serve().client);

    await page.findAll('[data-test="tab"]')[1]!.trigger('click');

    expect(page.get('[data-test="empty"]').text()).toBe('No duplicate works detected.');
  });

  it('shows a book pair with its editions and no dismiss button', async () => {
    const page = await mountPage(serve().client);

    await page.findAll('[data-test="tab"]')[2]!.trigger('click');

    expect(page.find('[data-test="dismiss"]').exists()).toBe(false);
    expect(page.find('[data-test="classic"]').exists()).toBe(false);
    expect(page.findAll('[data-test^="outcome-"]')).toHaveLength(4);
    expect(page.get('[data-test="book-edition"]').text()).toContain('Hardcover · edition 2');
    expect(page.get('[data-test="book-edition"]').text()).toContain('unknown publisher · Mar 2020 · no ISBN');
    expect(page.get('[data-test="book-edition"]').text()).toContain('1 owned copy: signed');
  });

  it('shows a book pair whose optional fields are null', async () => {
    const bare = (id: number) => ({
      id, title: 'Dune', authorName: null, editionCount: 1, copyCount: 2, dateAdded: '2026-01-02T00:00:00Z',
      editions: [{
        id, isbn: null, format: 'Hardcover', publisherId: null, publisherName: null, datePrinted: null,
        datePrintedPrecision: 'Day', editionNumber: null, copyLabels: [null, null],
      }],
    });
    const get = vi.fn().mockResolvedValue(answer(200, {
      ...report, books: [{ lower: bare(10), higher: bare(11), dismissed: null, matchReason: 'Same title' }],
    }));
    const page = await mountPage({ GET: get } as unknown as ApiClient);

    await page.findAll('[data-test="tab"]')[2]!.trigger('click');

    expect(page.findAll('[data-test="pair"]')).toHaveLength(1);
    expect(page.findAll('[data-test="book-edition"]')[0]!.text()).toContain('2 owned copies');
    expect(page.findAll('[data-test="book-edition"]')[0]!.text()).toContain('unknown publisher · no ISBN');
    expect(page.findAll('[data-test^="outcome-"]')).toHaveLength(4);
    expect(page.find('[data-test="error"]').exists()).toBe(false);
  });

  it('says which tab could not be drawn and still draws the others', async () => {
    const logged = vi.spyOn(console, 'error').mockImplementation(() => {});
    const broken = { ...report.books[0]!.lower, editions: [{ ...report.books[0]!.lower.editions[0]!, copyLabels: undefined }] };
    const get = vi.fn().mockResolvedValue(answer(200, { ...report, books: [{ ...report.books[0]!, lower: broken }] }));
    const page = await mountPage({ GET: get } as unknown as ApiClient);

    await page.findAll('[data-test="tab"]')[2]!.trigger('click');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toContain('The Books tab could not be shown.');
    expect(logged).toHaveBeenCalled();

    await page.findAll('[data-test="tab"]')[0]!.trigger('click');
    await flushPromises();
    expect(page.findAll('[data-test="pair"]')).toHaveLength(1);
    expect(page.get('[data-test="reason"]').text()).toBe('Same surname and initial');
  });

  it('dismisses a pair, says so and reloads', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    await page.get('[data-test="dismiss"]').trigger('click');
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/duplicates/dismissals', { body: { type: 'Author', idA: 1, idB: 2, note: null } });
    expect(page.get('[data-test="notice"]').text()).toBe('Pair dismissed — you can un-ignore it from the Dismissed section.');
    expect(server.get).toHaveBeenCalledTimes(2);
  });

  it('shows and hides dismissed pairs, and un-ignores one', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    expect(page.get('[data-test="toggle-dismissed"]').text()).toBe('Show dismissed authors (1)');
    await page.get('[data-test="toggle-dismissed"]').trigger('click');
    expect(page.get('[data-test="toggle-dismissed"]').text()).toBe('Hide dismissed authors (1)');
    expect(page.findAll('[data-test="pair"]')).toHaveLength(2);
    expect(page.findAll('[data-test="reason"]')[1]!.text()).toBe('Old match — dismissed 4 Mar 2026');

    await page.get('[data-test="unignore"]').trigger('click');
    await flushPromises();

    expect(server.del).toHaveBeenCalledWith('/api/duplicates/dismissals/{id}', { params: { path: { id: 7 } } });
    expect(page.get('[data-test="notice"]').text()).toBe('Pair un-ignored — back in the active list.');

    await page.get('[data-test="toggle-dismissed"]').trigger('click');
    expect(page.findAll('[data-test="pair"]')).toHaveLength(1);
  });

  it('shows a refused dismissal', async () => {
    const server = serve(vi.fn().mockResolvedValue(answer(400, { errors: { type: ['Use Author, Work, Book or Edition.'] } })));
    const page = await mountPage(server.client);

    await page.get('[data-test="dismiss"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('Use Author, Work, Book or Edition.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
  });

  it('shows a failed load', async () => {
    const client = { GET: vi.fn().mockResolvedValue(answer(500)) } as unknown as ApiClient;

    const page = await mountPage(client);

    expect(page.get('[data-test="failed"]').text()).toBe('The server answered 500.');
  });

  it('shows the explanation without a toggle, as Blazor does', async () => {
    const page = await mountPage(serve().client);

    expect(page.get('[data-test="explainer"]').text()).toContain('Candidate duplicate pairs');
    expect(page.find('[data-test="explainer-toggle"]').exists()).toBe(false);
  });

  it('wraps the tab strip on a phone instead of hiding tabs behind scroll arrows', async () => {
    const page = await mountPage(serve().client);

    expect(page.getComponent({ name: 'VTabs' }).props('showArrows')).toBeFalsy();
    expect(page.get('.v-tabs').classes()).toContain('bc-wrapping-tabs');
  });
});
