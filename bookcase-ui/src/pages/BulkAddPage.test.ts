import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import BulkAddPage from './BulkAddPage.vue';
import type { ApiClient } from '../api/client';
import * as scanner from '../scan/barcodeScanner';
import { createBookcaseVuetify } from '../theme/vuetify';
import * as camera from '../photos/camera';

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

function serve(lookups: Lookups, post = vi.fn(), providers: string[] = []) {
  const GET = vi.fn((path: string, init?: { params: { path: { isbn: string } } }) => {
    if (path === '/api/genres/options') return Promise.resolve(answer(200, [{ id: 3, name: 'Science fiction', parentGenreId: null, parentName: null }]));
    if (path === '/api/ai/providers') return Promise.resolve(answer(200, { providers, defaultProvider: providers[0] ?? null }));
    const result = lookups[init!.params.path.isbn] ?? answer(404, {});
    return result instanceof Error ? Promise.reject(result) : Promise.resolve(result);
  });
  return { GET, POST: post, client: { GET, POST: post } as unknown as ApiClient };
}

const dune = answer(200, { existing: null, match, seriesSuggestion: null, matchedGenreIds: [3], aiGenreIds: [] });
const emma = answer(200, { existing: owned, match: null, seriesSuggestion: null, matchedGenreIds: [], aiGenreIds: [] });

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

  it('scrolls the first failed row into view after Accept all and says how many were not saved', async () => {
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    const post = vi.fn()
      .mockResolvedValueOnce(answer(201, { copyId: 1 }))
      .mockResolvedValueOnce(answer(400, { detail: 'No.' }));
    const page = await mountPage(serve({ a: dune, b: dune, c: dune }, post).client);
    await add(page, 'a');
    await add(page, 'b');
    await add(page, 'c');
    expect(page.find('[data-test="accept-failed"]').exists()).toBe(false);

    await page.get('[data-test="accept-all"]').trigger('click');
    await flushPromises();

    expect(scrollIntoView).toHaveBeenCalledTimes(1);
    expect(page.get('[data-test="accept-failed"]').text()).toContain('1 row was not saved.');
    expect(page.get('[data-test="accept-failed"]').attributes('role')).toBe('alert');

    await page.get('[data-test="go-to-failed"]').trigger('click');

    expect(scrollIntoView).toHaveBeenCalledTimes(2);
    delete (Element.prototype as Partial<Element>).scrollIntoView;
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

  it('scans into the short camera view', async () => {
    vi.mocked(scanner.startScan).mockResolvedValue(vi.fn().mockResolvedValue(undefined));
    const page = await mountPage(serve({}).client);

    await page.get('[data-test="scan"]').trigger('click');
    await flushPromises();

    const host = vi.mocked(scanner.startScan).mock.calls[0]![0];
    expect(host.id).toBe('bulk-scan-host');
    expect(host.classList).toContain('bc-camera');
  });

  it('says when the camera could not be opened', async () => {
    vi.mocked(scanner.startScan).mockRejectedValue(new Error('denied'));
    const page = await mountPage(serve({}).client);

    await page.get('[data-test="scan"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="scan-error"]').text()).toContain('camera could not be opened');
  });

  const lookupQuery = (get: { mock: { calls: unknown[][] } }) =>
    (get.mock.calls.find(([path]) => path === '/api/lookups/isbn/{isbn}')![1] as { params: { query: unknown } }).params.query;

  it('passes the chosen provider to the lookup and leaves the AI switch off', async () => {
    const { client, GET } = serve({ '9780441172719': dune }, vi.fn(), ['Anthropic', 'AzureOpenAI']);
    const page = await mountPage(client);

    await add(page, '9780441172719');

    expect(page.findComponent({ name: 'VSelect' }).props('items')).toEqual([
      { title: 'Anthropic (Claude)', value: 'Anthropic' },
      { title: 'Azure OpenAI (GPT-4o)', value: 'AzureOpenAI' },
    ]);
    expect(page.find('[data-test="no-provider"]').exists()).toBe(false);
    expect(lookupQuery(GET)).toEqual({ provider: 'Anthropic' });
  });

  it('disables the AI genres switch without providers', async () => {
    const page = await mountPage(serve({ '9780441172719': dune }).client);

    expect(page.find('[data-test="provider"]').exists()).toBe(false);
    expect(page.get('[data-test="no-provider"]').text()).toBe('No AI provider configured');
    expect(page.get('[data-test="ask-ai"] input').attributes('disabled')).toBeDefined();
  });

  it('asks AI for genres and marks the ones it suggested', async () => {
    const withAi = answer(200, { existing: null, match, seriesSuggestion: null, matchedGenreIds: [3], aiGenreIds: [3] });
    const { client, GET } = serve({ '9780441172719': withAi }, vi.fn(), ['Anthropic']);
    const page = await mountPage(client);

    await page.get('[data-test="ask-ai"] input').setValue(true);
    await add(page, '9780441172719');

    expect(lookupQuery(GET)).toEqual({ provider: 'Anthropic', askAiForGenres: true });
    expect(page.get('[data-test="genre"]').text()).toBe('Science fictionAI');
    expect(page.find('[data-test="ai-genre"]').exists()).toBe(true);
  });

  describe('photo ISBN', () => {
    const stopCamera = vi.fn();
    const capture = vi.fn();

    beforeEach(() => {
      stopCamera.mockReset();
      capture.mockReset().mockResolvedValue(new Blob(['x'], { type: 'image/jpeg' }));
      vi.spyOn(camera, 'startCamera').mockResolvedValue({ capture, stop: stopCamera });
    });

    async function photographWith(post: Parameters<typeof serve>[1]) {
      const page = await mountPage(serve({ '9780441172719': dune }, post, ['Anthropic']).client);
      await page.get('[data-test="photo"]').trigger('click');
      await flushPromises();
      await page.get('[data-test="capture"]').trigger('click');
      await flushPromises();
      return page;
    }

    it('opens the camera in the short camera view', async () => {
      const page = await mountPage(serve({}).client);

      await page.get('[data-test="photo"]').trigger('click');
      await flushPromises();

      expect(vi.mocked(camera.startCamera).mock.calls[0]![0].classList).toContain('bc-camera');
    });

    it('adds a row from the ISBN read off the photo, sends the provider, and keeps the camera until cancelled', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, { isbn: '978-0441172719' }));
      const page = await photographWith(post);

      expect(post.mock.calls[0]![0]).toBe('/api/lookups/photo/isbn');
      expect(post.mock.calls[0]![1].params.query).toEqual({ provider: 'Anthropic' });
      expect((post.mock.calls[0]![1].bodySerializer() as FormData).get('photo')).toBeInstanceOf(Blob);
      expect(titles(page)).toEqual(['Dune']);
      expect(stopCamera).not.toHaveBeenCalled();

      await page.get('[data-test="photo"]').trigger('click');

      expect(stopCamera).toHaveBeenCalled();
    });

    it('ignores an ISBN already in the grid', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, { isbn: '9780441172719' }));
      const page = await photographWith(post);
      await page.get('[data-test="capture"]').trigger('click');
      await flushPromises();

      expect(titles(page)).toEqual(['Dune']);
    });

    it('shows the server detail on 422 and 503', async () => {
      const post = vi.fn()
        .mockResolvedValueOnce(answer(422, { detail: 'No ISBN seen.' }))
        .mockResolvedValueOnce(answer(503, { detail: 'No provider.' }));
      const page = await photographWith(post);
      expect(page.get('[data-test="photo-error"]').text()).toBe('No ISBN seen.');

      await page.get('[data-test="capture"]').trigger('click');
      await flushPromises();

      expect(page.get('[data-test="photo-error"]').text()).toBe('No provider.');
      expect(page.find('[data-test="row"]').exists()).toBe(false);
    });

    it('rejects a returned ISBN that is not 10 or 13 characters', async () => {
      const page = await photographWith(vi.fn().mockResolvedValue(answer(200, { isbn: '12-345' })));

      expect(page.get('[data-test="photo-error"]').text()).toContain('did not look like an ISBN');
      expect(page.find('[data-test="row"]').exists()).toBe(false);
    });

    it('stops the scanner when photo opens and the camera when the page goes', async () => {
      const stopScan = vi.fn().mockResolvedValue(undefined);
      vi.mocked(scanner.startScan).mockResolvedValue(stopScan);
      const page = await mountPage(serve({}).client);

      await page.get('[data-test="scan"]').trigger('click');
      await flushPromises();
      await page.get('[data-test="photo"]').trigger('click');
      await flushPromises();
      expect(stopScan).toHaveBeenCalled();

      page.unmount();
      expect(stopCamera).toHaveBeenCalled();
    });
  });

  it('shows a series suggestion on a pending row, accepts an existing series and undoes it', async () => {
    // Vitest runs with base '/'; a base other than the root shows the links follow it.
    vi.stubEnv('BASE_URL', '/app/');
    const suggestion = { seriesId: 5, seriesName: 'Dune Chronicles', seriesType: 'Series', reason: 'ApiMatchExisting', message: 'Part of Dune Chronicles', suggestedOrder: 1 };
    const post = vi.fn().mockResolvedValue(answer(404, {}));
    const page = await mountPage(serve({ '9780441172719': answer(200, { existing: null, match, seriesSuggestion: suggestion, matchedGenreIds: [], aiGenreIds: [] }) }, post).client);
    await add(page, '9780441172719');

    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Part of Dune Chronicles');
    // The Vue series page under the built app's base, in a new tab so the scanned rows (held only in page memory) survive.
    expect(page.get('[data-test="view-series"]').attributes()).toMatchObject({ href: '/app/series/5', target: '_blank' });

    await page.get('[data-test="accept-series"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Series: Dune Chronicles #1');
    expect(post).not.toHaveBeenCalled();

    await page.get('[data-test="undo-series"]').trigger('click');
    expect(page.find('[data-test="accept-series"]').exists()).toBe(true);
    vi.unstubAllEnvs();
  });

  it('creates a new series on accept and sends it with the book', async () => {
    const suggestion = { seriesId: null, seriesName: 'Foundation', seriesType: 'Series', reason: 'ApiMatchNewSeries', message: 'Looks like Foundation', suggestedOrderDisplay: '2a' };
    const post = vi.fn((path: string) => {
      if (path === '/api/series') return Promise.resolve(answer(201, { id: 11 }));
      if (path === '/api/books/scanned-copies') return Promise.resolve(answer(404, {}));
      return Promise.resolve(answer(201, { bookId: 1 }));
    });
    const page = await mountPage(serve({ '9780441172719': answer(200, { existing: null, match, seriesSuggestion: suggestion, matchedGenreIds: [], aiGenreIds: [] }) }, post).client);
    await add(page, '9780441172719');

    await page.get('[data-test="accept-series"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/series', { body: { name: 'Foundation', author: null, type: 'Series', expectedCount: null, description: null } });
    const calls = post.mock.calls as unknown as [string, { body: { series: unknown } }][];
    expect(calls.find(([path]) => path === '/api/books')![1].body.series).toEqual({ seriesId: 11, name: null, orderLabel: '2a' });
  });

  it('offers no Accept for a local guess', async () => {
    const guess = { seriesId: null, seriesName: 'Guess', seriesType: 'Series', reason: 'AuthorMatch', message: 'Maybe a series' };
    const page = await mountPage(serve({ '9780441172719': answer(200, { existing: null, match, seriesSuggestion: guess, matchedGenreIds: [], aiGenreIds: [] }) }).client);
    await add(page, '9780441172719');

    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Maybe a series');
    expect(page.find('[data-test="accept-series"]').exists()).toBe(false);
  });

  it('puts Scan barcode first as a filled button, with Photo ISBN beside it as the secondary', async () => {
    const page = await mountPage(serve({}).client);

    const camera = page.get('[data-test="camera-actions"]');
    const isbn = page.get('[data-test="isbn"]').element;
    expect(camera.element.compareDocumentPosition(isbn) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const buttons = camera.findAll('button');
    expect(buttons.map((button) => button.attributes('data-test'))).toEqual(['scan', 'photo']);
    expect(buttons[0]!.classes()).toContain('v-btn--variant-flat');
    expect(buttons[1]!.classes()).toContain('v-btn--variant-outlined');
  });

  it('links back to home', async () => {
    const page = await mountPage(serve({}).client);

    expect(page.get('[data-test="back-home"]').attributes('href')).toBe('/app/');
  });
});
