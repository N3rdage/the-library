import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import BulkAddPage from './BulkAddPage.vue';
import type { ApiClient } from '../api/client';
import * as scanner from '../scan/barcodeScanner';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../scan/barcodeScanner', () => ({ startScan: vi.fn() }));

enableAutoUnmount(afterEach);

const match = {
  isbn: '9780441172719', title: 'Dune', subtitle: null, author: 'Frank Herbert', publisher: 'Ace', genreCandidates: [],
  datePrinted: null, coverUrl: 'https://c/dune.jpg', source: 'Open Library',
};
const owned = {
  bookId: 1, editionId: 2, title: 'Emma', authors: 'Jane Austen', copyCount: 1, leadWorkSubtitle: null,
  leadWorkAuthorship: 'Jane Austen', coverUrl: null, publisher: null, datePrinted: null, datePrintedPrecision: 'Day', format: 'Hardcover',
};

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

type Lookups = Record<string, ReturnType<typeof answer> | Error>;

function serve(lookups: Lookups, post = vi.fn()) {
  const GET = vi.fn((path: string, init?: { params: { path: { isbn: string } } }) => {
    if (path === '/api/genres/options') return Promise.resolve(answer(200, [{ id: 3, name: 'Science fiction', parentGenreId: null, parentName: null }]));
    const result = lookups[init!.params.path.isbn] ?? answer(404, {});
    return result instanceof Error ? Promise.reject(result) : Promise.resolve(result);
  });
  return { GET, POST: post, client: { GET, POST: post } as unknown as ApiClient };
}

const dune = answer(200, { existing: null, match, seriesSuggestion: null, matchedGenreIds: [3] });
const emma = answer(200, { existing: owned, match: null, seriesSuggestion: null, matchedGenreIds: [] });

async function mountPage(client: ApiClient) {
  const router = createRouter({ history: createMemoryHistory('/app/'), routes: [{ path: '/', name: 'home', component: { render: () => null } }] });
  const page = mount(BulkAddPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

type Page = Awaited<ReturnType<typeof mountPage>>;

async function add(page: Page, isbn: string) {
  await page.get('[data-test="isbn"] input').setValue(isbn);
  await page.get('[data-test="add"]').trigger('click');
  await flushPromises();
}

const titles = (page: Page) => page.findAll('[data-test="row"]').map((row) => row.find('[data-test="title"]').text());

beforeEach(() => {
  vi.mocked(scanner.startScan).mockReset();
});

describe('BulkAddPage', () => {
  it('opens a help dialog', async () => {
    // Vuetify positions an open dialog from the visual viewport, which jsdom lacks.
    vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
    const page = await mountPage(serve({}).client);

    await page.get('[data-test="help"]').trigger('click');
    await vi.waitFor(() => expect(document.body.querySelector('[data-test="help-dialog"]')).not.toBeNull());

    expect(document.body.querySelector('[data-test="help-dialog"]')!.textContent).toContain('Accept all saves every found row');
    page.unmount();
    vi.unstubAllGlobals();
  });

  it('adds a looked-up ISBN to the top, clears the input and shows genre names', async () => {
    const page = await mountPage(serve({ '9780441172719': dune, '9780141439587': emma }).client);

    await add(page, '978-0441172719');
    await add(page, '9780141439587');

    expect(titles(page)).toEqual(['Emma', 'Dune']);
    expect((page.get('[data-test="isbn"] input').element as HTMLInputElement).value).toBe('');
    const [first, second] = page.findAll('[data-test="row"]');
    expect(first!.get('[data-test="status"]').text()).toBe('In library');
    expect(first!.get('[data-test="source"]').text()).toBe('Local library');
    expect(second!.get('[data-test="status"]').text()).toBe('Found');
    expect(second!.get('[data-test="genre"]').text()).toBe('Science fiction');
    expect((second!.get('[data-test="author-input"] input').element as HTMLInputElement).value).toBe('Frank Herbert');
    expect(page.find('[data-test="accept-all"]').exists()).toBe(true);
  });

  it('shows a miss and a failed lookup as Not found with an editable title', async () => {
    const page = await mountPage(serve({ '2': new TypeError('offline') }).client);

    await add(page, '1');
    await add(page, '2');

    const inputs = page.findAll('[data-test="title-input"] input').map((input) => (input.element as HTMLInputElement).value);
    expect(inputs).toEqual(['Unknown book - 2', 'Unknown book - 1']);
    expect(page.findAll('[data-test="status"]').map((status) => status.text())).toEqual(['Not found', 'Not found']);
    expect(page.findAll('[data-test="follow-up"]')[0]!.text()).toBe('Add as follow-up');
  });

  it('accepts a row, which leaves the grid, and keeps a refused one with its error', async () => {
    const post = vi.fn()
      .mockResolvedValueOnce(answer(404, {}))
      .mockResolvedValueOnce(answer(409, { detail: 'Already there.' }))
      .mockResolvedValueOnce(answer(404, {}))
      .mockResolvedValueOnce(answer(201, { bookId: 9 }));
    const page = await mountPage(serve({ '9780441172719': dune }, post).client);
    await add(page, '9780441172719');

    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="row-error"]').text()).toBe('Already there.');
    expect(titles(page)).toEqual(['Dune']);

    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="row"]').exists()).toBe(false);
    expect(post.mock.calls[3]![1].body).toMatchObject({ title: 'Dune', edition: { isbn: '9780441172719' }, tags: [] });
  });

  it('saves a follow-up with the follow-up tag', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { copyId: 1 }));
    const page = await mountPage(serve({ '9780441172719': dune }, post).client);
    await add(page, '9780441172719');

    await page.get('[data-test="follow-up"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/scanned-copies', { body: { isbn: '9780441172719', tags: ['follow-up'] } });
    expect(page.find('[data-test="row"]').exists()).toBe(false);
  });

  it('adds a copy of an owned row, or skips it as a duplicate', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { copyId: 1 }));
    const page = await mountPage(serve({ '9780141439587': emma }, post).client);
    await add(page, '9780141439587');
    await add(page, '9780141439587');
    expect(page.find('[data-test="accept"]').exists()).toBe(false);

    await page.findAll('[data-test="skip"]')[0]!.trigger('click');
    expect(page.findAll('[data-test="status"]')[0]!.text()).toBe('Duplicate');
    expect(page.findAll('[data-test="done"]')).toHaveLength(1);

    await page.get('[data-test="add-copy"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
    expect(page.findAll('[data-test="row"]')).toHaveLength(1);
  });

  it('accepts all found rows in grid order and stops at the first refusal', async () => {
    const post = vi.fn()
      .mockResolvedValueOnce(answer(201, { copyId: 1 }))
      .mockResolvedValueOnce(answer(400, { detail: 'No.' }));
    const page = await mountPage(serve({ a: dune, b: dune, c: dune }, post).client);
    await add(page, 'a');
    await add(page, 'b');
    await add(page, 'c');

    await page.get('[data-test="accept-all"]').trigger('click');
    await flushPromises();

    expect(post.mock.calls.map(([, init]) => init.body.isbn)).toEqual(['c', 'b']);
    expect(page.findAll('[data-test="row"]')).toHaveLength(2);
    expect(page.get('[data-test="row-error"]').text()).toBe('No.');
  });

  it('removes a row', async () => {
    const page = await mountPage(serve({ '9780441172719': dune }).client);
    await add(page, '9780441172719');

    await page.get('[data-test="remove"]').trigger('click');

    expect(page.find('[data-test="row"]').exists()).toBe(false);
  });

  it('adds scanned ISBNs live, ignoring one already in the grid, until stopped', async () => {
    const stop = vi.fn().mockResolvedValue(undefined);
    let onIsbn: (isbn: string) => void = () => undefined;
    vi.mocked(scanner.startScan).mockImplementation((_host, callback) => {
      onIsbn = callback;
      return Promise.resolve(stop);
    });
    const page = await mountPage(serve({ '9780441172719': dune }).client);

    await page.get('[data-test="scan"]').trigger('click');
    await flushPromises();
    onIsbn('9780441172719');
    onIsbn('9780441172719');
    await flushPromises();

    expect(titles(page)).toEqual(['Dune']);
    await page.get('[data-test="scan"]').trigger('click');
    expect(stop).toHaveBeenCalled();
  });

  it('says when the camera could not be opened', async () => {
    vi.mocked(scanner.startScan).mockRejectedValue(new Error('denied'));
    const page = await mountPage(serve({}).client);

    await page.get('[data-test="scan"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="scan-error"]').text()).toContain('camera could not be opened');
  });

  it('links back to home', async () => {
    const page = await mountPage(serve({}).client);

    expect(page.get('[data-test="back-home"]').attributes('href')).toBe('/app/');
  });
});
