import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createMemoryHistory, createRouter } from 'vue-router';
import AddBookPage from './AddBookPage.vue';
import GenrePicker from './GenrePicker.vue';
import SeriesPicker from './SeriesPicker.vue';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import { emptyForm, emptyRow, type AddBookForm, type CreateBookRequest } from './addBookRules';
import { draftDatabaseName, loadDraft, saveDraft } from '../drafts/draftStore';
import { createBookcaseVuetify } from '../theme/vuetify';
import type { VCombobox, VSelect } from 'vuetify/components';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));
vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => new Response('cropped photo').blob()) }));

const key = 'add-book';
const photosKey = 'add-book-photos';

// jsdom's Blob cannot be stored by fake-indexeddb; the Blob Response hands back is Node's own.
function storedCover(): Promise<Blob> {
  return new Response('c').blob();
}

// IndexedDB answers on later timers than a microtask flush waits for, and no
// fixed wait can promise how much later, so each call site polls the state it
// expects (a thrown assertion means not yet).
async function settle(until: () => unknown) {
  await vi.waitFor(until);
  await flushPromises();
}

const draftGone = (draftKey: string) => async () => expect(await loadDraft(draftKey)).toBeUndefined();

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const catalogueNames = ['Open Library', 'Google Books'];

// The title/author search's answer: what was found, and which catalogues failed.
function searched(candidates: unknown[], failed: string[] = []): Answer {
  return answer(200, {
    candidates,
    answeredCatalogues: catalogueNames.filter((name) => !failed.includes(name)),
    failedCatalogues: failed,
  });
}

interface PickerLists {
  series: unknown[];
  genres: unknown[];
  publishers?: unknown[];
}

// The picker lists load on mount through the same GET; `lists` answers them and
// `get` the lookups. A null `lists` is no signal at all.
function fakeClient(post: ReturnType<typeof vi.fn>, get = vi.fn(), lists: PickerLists | null = { series: [], genres: [] }) {
  const GET = (path: string, init?: unknown) => {
    const listed = ['/api/ai/providers', '/api/series/options', '/api/genres/options', '/api/publishers/options'];
    if (!listed.includes(path)) return get(path, init) as unknown;
    if (!lists) return Promise.reject(new TypeError('offline'));
    const byPath: Record<string, unknown> = {
      '/api/ai/providers': { providers: [], defaultProvider: null },
      '/api/series/options': lists.series,
      '/api/genres/options': lists.genres,
      '/api/publishers/options': lists.publishers ?? [],
    };
    return Promise.resolve(answer(200, byPath[path]));
  };
  return { POST: post, GET } as never;
}

const bookDetail = { name: 'book-detail', path: '/books/:id', component: { template: '<div />' } };
const emptyRouter = () => createRouter({ history: createMemoryHistory(), routes: [bookDetail] });

function mountPage(client: never, router = emptyRouter()) {
  return mount(AddBookPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
}

async function mountAt(client: never, query: string) {
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/add', component: AddBookPage }, bookDetail] });
  await router.push(`/add${query}`);
  return mountPage(client, router);
}

async function mountWithDraft(client: never, changes: Partial<AddBookForm> = {}) {
  await saveDraft(key, { ...emptyForm(), title: 'Dune', authors: ['Frank Herbert'], isbn: '9780441172719', ...changes });
  const page = mountPage(client);
  await settle(() => expect(page.find('[data-test="draft-restored"]').exists()).toBe(true));
  return page;
}

async function save(page: ReturnType<typeof mountPage>, until: () => unknown) {
  await page.get('form').trigger('submit');
  await settle(until);
}

const noticeText = (page: ReturnType<typeof mountPage>) => page.get('[data-test="notice"]').text();

const existingMatch = {
  bookId: 7,
  editionId: 12,
  title: 'Dune',
  authors: 'Frank Herbert',
  copyCount: 1,
  format: 'TradePaperback',
};

// jsdom has no object URLs.
const revokeObjectURL = vi.fn();
let madeUrls = 0;

beforeEach(() => {
  revokeObjectURL.mockClear();
  URL.createObjectURL = () => `blob:photo-${++madeUrls}`;
  URL.revokeObjectURL = revokeObjectURL;
});

beforeEach(() => {
  // Vitest runs with base '/'; a base other than the root shows the links follow it.
  vi.stubEnv('BASE_URL', '/app/');
});

// A page left mounted keeps Vuetify's image polling after the file's window is
// gone, which fails the run with "window is not defined".
enableAutoUnmount(afterEach);

afterEach(async () => {
  vi.unstubAllEnvs();
  await deleteDB(draftDatabaseName);
});

describe('AddBookPage', () => {
  it('restores the draft with its time and fills the form', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()));

    expect(page.get('[data-test="draft-restored"]').text()).toMatch(/^Draft from .+ restored/);
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
  });

  it('keeps the stored time when it only restores', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const before = (await loadDraft(key))?.savedAt;
    const page = mountPage(fakeClient(vi.fn()));
    await settle(() => expect(page.find('[data-test="draft-restored"]').exists()).toBe(true));

    expect((await loadDraft(key))?.savedAt).toBe(before);
  });

  it('sends every author the draft holds, and a removed author chip is not sent', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7 }));
    const page = await mountWithDraft(fakeClient(post), { authors: ['Frank Herbert', 'Brian Herbert'] });
    expect(page.findAll('[data-test="authors"] .v-chip')).toHaveLength(2);

    await page.findAll('[data-test="authors"] .v-chip__close')[1]!.trigger('click');
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.work).toMatchObject({ authors: ['Frank Herbert'], contributors: null });
  });

  it('turns the single author of a draft saved earlier into an author chip', async () => {
    await saveDraft(key, { ...emptyForm(), authors: undefined, title: 'Dune', author: 'Frank Herbert' });
    const page = mountPage(fakeClient(vi.fn()));
    await settle(() => expect(page.find('[data-test="draft-restored"]').exists()).toBe(true));

    expect(page.get('[data-test="authors"]').text()).toContain('Frank Herbert');
  });

  it('discards the draft and resets the form', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()));

    await page.get('[data-test="discard-draft"]').trigger('click');
    await settle(async () => {
      expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
      await draftGone(key)();
    });

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
  });

  it('saves a draft on every change', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();

    await page.get('[data-test="title"] input').setValue('Emma');
    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma'));
  });

  it('sends the mapped request, then clears the draft and shows the wishlist message', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: 'Removed from the wishlist.' }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, async () => {
      expect(noticeText(page)).toContain('Removed from the wishlist.');
      await draftGone(key)();
    });

    expect(post).toHaveBeenCalledWith('/api/books', {
      body: expect.objectContaining({ title: 'Dune', work: expect.objectContaining({ synopsisSource: 'None' }) }),
    });
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
  });

  it('sends the chosen series, its order and the genres, and keeps them in the draft', async () => {
    const lists = {
      series: [{ id: 4, name: 'Dune Chronicles', type: 'Series' }],
      genres: [{ id: 2, name: 'Space opera', parentGenreId: 1, parentName: 'Science fiction' }],
    };
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: null }));
    const page = await mountWithDraft(fakeClient(post, vi.fn(), lists));

    const series = page.findComponent(SeriesPicker).findComponent({ name: 'VAutocomplete' });
    series.vm.$emit('update:modelValue', { key: 'series-4', title: 'Dune Chronicles', seriesId: 4, name: 'Dune Chronicles' });
    await settle(() => expect(page.find('[data-test="series-order"] input').exists()).toBe(true));
    await page.get('[data-test="series-order"] input').setValue('2');
    page.findComponent(GenrePicker).findComponent({ name: 'VAutocomplete' }).vm.$emit('update:modelValue', [2]);
    await settle(async () =>
      expect((await loadDraft<AddBookForm>(key))?.value).toMatchObject({ seriesId: 4, seriesOrder: '2', genreIds: [2] }),
    );
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1]).toMatchObject({
      body: { series: { seriesId: 4, name: null, orderLabel: '2' }, work: { genreIds: [2] } },
    });
  });

  it('suggests the existing publishers the endpoint lists', async () => {
    const lists = { series: [], genres: [], publishers: [{ id: 1, name: 'Penguin' }, { id: 2, name: 'Ace' }] };
    const page = await mountWithDraft(fakeClient(vi.fn(), vi.fn(), lists));

    const publisher = page.findComponent<typeof VCombobox>('[data-test="publisher"]');
    await settle(() => expect(publisher.props('items')).toEqual(['Penguin', 'Ace']));
  });

  it('sends a typed publisher that matches no suggestion as it was typed', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7 }));
    const lists = { series: [], genres: [], publishers: [{ id: 1, name: 'Penguin' }] };
    const page = await mountWithDraft(fakeClient(post, vi.fn(), lists));

    await page.get('[data-test="publisher"] input[type="text"]').setValue('Tiny Press');
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.edition).toMatchObject({ publisher: 'Tiny Press' });
  });

  it('sends the suggestion picked as the publisher', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7 }));
    const lists = { series: [], genres: [], publishers: [{ id: 1, name: 'Penguin' }] };
    const page = await mountWithDraft(fakeClient(post, vi.fn(), lists));

    page.findComponent<typeof VCombobox>('[data-test="publisher"]').vm.$emit('update:modelValue', 'Penguin');
    await flushPromises();
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.edition).toMatchObject({ publisher: 'Penguin' });
  });

  it('still saves when the series and genre lists cannot be loaded', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: null }));
    const page = await mountWithDraft(fakeClient(post, vi.fn(), null));

    await settle(() => {
      expect(page.text()).toContain('The series list could not be loaded');
      expect(page.text()).toContain('The genre list could not be loaded');
    });
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1]).toMatchObject({ body: { series: null, work: { genreIds: null } } });
  });

  it('uploads the kept cover photo after a successful save, then clears the photos', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(201, { bookId: 7, wishlistMessage: null }))
      .mockResolvedValueOnce(answer(200, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, async () => {
      expect(post).toHaveBeenCalledTimes(2);
      expect(noticeText(page)).toMatch(/^Saved\./);
      await draftGone(photosKey)();
    });

    expect(post.mock.calls.map(([path]) => path)).toEqual(['/api/books', '/api/books/{bookId}/cover']);
    expect(post.mock.calls[1]![1]).toMatchObject({ params: { path: { bookId: 7 } } });
  });

  it('says the book was saved when the cover upload fails', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(201, { bookId: 7, wishlistMessage: null }))
      .mockResolvedValueOnce(answer(502, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => expect(noticeText(page)).toContain('The book was saved, but its cover photo was not uploaded'));

    expect(await loadDraft(key)).toBeUndefined();
  });

  describe('cropping a chosen cover photo', () => {
    const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

    async function chooseCover() {
      URL.createObjectURL = () => 'blob:crop';
      URL.revokeObjectURL = () => undefined;
      const page = mount(AddBookPage, {
        props: { client: fakeClient(vi.fn()) },
        global: { plugins: [emptyRouter(), createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
      });
      await flushPromises();
      const field = page.get('[data-test="cover-photo"]');
      Object.defineProperty(field.element, 'files', { value: [new File(['jpeg'], 'cover.jpg')], configurable: true });
      await field.trigger('change');
      await flushPromises();
      return page;
    }

    it('keeps the cropped photo as the cover', async () => {
      const page = await chooseCover();

      await page.get('[data-test="crop-use"]').trigger('click');

      await settle(async () => expect((await loadDraft<{ cover: Blob }>(photosKey))?.value.cover).toHaveProperty('size', 13));
      expect(page.find('[data-test="remove-cover"]').exists()).toBe(true);
    });

    it('crops a photo taken with the in-page camera', async () => {
      const page = await chooseCover();
      await page.get('[data-test="crop-cancel"]').trigger('click');
      await flushPromises();

      page.findAllComponents(PhotoSourceButtons)[1]!.vm.$emit('captured', new Blob(['shot']));
      await flushPromises();

      expect(page.find('[data-test="crop-use"]').exists()).toBe(true);
    });

    it('keeps no cover when the crop is cancelled', async () => {
      const page = await chooseCover();

      await page.get('[data-test="crop-cancel"]').trigger('click');
      await flushPromises();

      expect(page.find('[data-test="remove-cover"]').exists()).toBe(false);
    });
  });

  it('does not upload the cover when the save fails', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi.fn().mockResolvedValue(answer(500, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => expect(noticeText(page)).toContain('The server answered 500'));

    expect(post).toHaveBeenCalledTimes(1);
    expect((await loadDraft<{ cover: Blob }>(photosKey))?.value.cover).toHaveProperty('size', 1);
  });

  it('asks for the photos again once, then forgets the draft that could not be restored', async () => {
    await saveDraft(photosKey, { lookup: [{ not: 'a blob' }], cover: null });
    const page = mountPage(fakeClient(vi.fn()));
    await settle(async () => {
      expect(noticeText(page)).toBe('Your chosen photos could not be restored. Please choose them again.');
      await draftGone(photosKey)();
    });

    const again = mountPage(fakeClient(vi.fn()));
    await flushPromises();
    await vi.waitFor(async () => expect(await loadDraft(photosKey)).toBeUndefined());
    await flushPromises();

    expect(again.find('[data-test="notice"]').exists()).toBe(false);
  });

  it('does not call the server while the form breaks a rule', async () => {
    const post = vi.fn();
    const page = await mountWithDraft(fakeClient(post), { authors: [] });

    await save(page, () => expect(page.get('[data-test="authors"]').text()).toContain('Enter an author or another contributor.'));

    expect(post).not.toHaveBeenCalled();
  });

  it('says beside Save what a refused save is missing and moves to the first field', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()), { authors: [], title: 'Dune' });
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');

    await save(page, () => expect(page.get('[data-test="refusal"]').text()).toContain('Enter an author or another contributor.'));

    expect(page.get('[data-test="refusal"]').attributes('role')).toBe('alert');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Authors');
    expect(focus).toHaveBeenCalled();
    focus.mockRestore();
  });

  it('lists a server refusal beside Save, general messages included', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { 'edition.isbn': ['The ISBN is wrong.'], '': ['Something else.'] } }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => expect(page.get('[data-test="refusal"]').text()).toContain('Something else.'));

    expect(page.get('[data-test="refusal"]').text()).toContain('The ISBN is wrong.');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to ISBN');
  });

  it('lists the fields in the order the page shows them, the ISBN above the title', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { title: ['Name it.'], 'edition.isbn': ['The ISBN is wrong.'] } }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => expect(page.get('[data-test="refusal"]').text()).toContain('Name it.'));

    expect(page.findAll('[data-test="go-to-field"]').map((button) => button.text())).toEqual(['Go to ISBN', 'Go to Title']);
  });

  it('shows the cover photo that will be saved and revokes its URL when it goes', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const page = await mountWithDraft(fakeClient(vi.fn()));
    await settle(() => expect(page.find('[data-test="cover-preview"]').exists()).toBe(true));
    const url = page.get('[data-test="cover-preview"] img').attributes('src');

    await page.get('[data-test="remove-cover"]').trigger('click');

    await settle(() => expect(page.find('[data-test="cover-preview"]').exists()).toBe(false));
    expect(revokeObjectURL).toHaveBeenCalledWith(url);
  });

  it('says there is no signal and keeps the draft when the request fails', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => expect(noticeText(page)).toContain('no signal'));

    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Dune');
  });

  it('shows a 400 problem against its fields and keeps the draft', async () => {
    const post = vi
      .fn()
      .mockResolvedValue(answer(400, { errors: { 'edition.datePrinted': ['Could not read that date.'], body: ['Odd.'] } }));
    const page = await mountWithDraft(fakeClient(post), { datePrinted: 'someday' });

    await save(page, () => expect(page.get('[data-test="datePrinted"]').text()).toContain('Could not read that date.'));

    expect(page.get('[data-test="general-error"]').text()).toBe('Odd.');
    expect(await loadDraft(key)).toBeDefined();
  });

  it('shows a series or genre problem on its picker, not among the general messages', async () => {
    const errors = { series: ['That series cannot be used.'], 'work.genreIds[0]': ['That genre does not exist.'] };
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { ...errors, body: ['Odd.'] } }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page, () => {
      expect(page.findComponent(SeriesPicker).text()).toContain('That series cannot be used.');
      expect(page.findComponent(GenrePicker).text()).toContain('That genre does not exist.');
    });

    expect(page.findAll('[data-test="general-error"]').map((alert) => alert.text())).toEqual(['Odd.']);
  });

  it('makes one request when the form is submitted twice while the first is pending', async () => {
    let finish: (value: Answer) => void = () => undefined;
    const post = vi.fn().mockReturnValue(new Promise<Answer>((resolve) => (finish = resolve)));
    const page = await mountWithDraft(fakeClient(post));

    await page.get('form').trigger('submit');
    await page.get('form').trigger('submit');
    finish(answer(201, { bookId: 7 }));
    await settle(() => expect(noticeText(page)).toMatch(/^Saved\./));

    expect(post).toHaveBeenCalledTimes(1);
  });

  it('keeps what was typed before the stored draft finished loading', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const page = mountPage(fakeClient(vi.fn()));
    await page.get('[data-test="title"] input').setValue('Emma');
    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma'));

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Emma');
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
  });

  describe('when the book is already in the library', () => {
    const taken = '“Dune” with ISBN 9780441172719 is already in the library.';

    async function conflicted(post: ReturnType<typeof vi.fn>) {
      const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null, subjectGenres: [] }));
      const page = await mountWithDraft(fakeClient(post, get), { copyCondition: 'Fine' });
      await save(page, () => expect(page.find('[data-test="existing"]').exists()).toBe(true));
      return { page, get };
    }

    it('shows the existing book on a 409 and adds another copy to it', async () => {
      const post = vi
        .fn()
        .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: taken }))
        .mockResolvedValueOnce(answer(201, { copyId: 3 }));
      const { page, get } = await conflicted(post);

      expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
      expect(noticeText(page)).toContain(taken);
      expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');

      await page.get('[data-test="add-copy"]').trigger('click');
      await settle(async () => {
        expect(noticeText(page)).toBe('Added another copy of Dune.');
        await draftGone(key)();
      });

      expect(post).toHaveBeenLastCalledWith('/api/editions/{editionId}/copies', {
        params: { path: { editionId: 12 } },
        body: { condition: 'Fine', dateAcquired: null, notes: null, label: null },
      });
      expect(page.find('[data-test="existing"]').exists()).toBe(false);
    });

    it('keeps the draft when adding the copy fails', async () => {
      const post = vi
        .fn()
        .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: 'Already in the library.' }))
        .mockRejectedValueOnce(new TypeError('Failed to fetch'));
      const { page } = await conflicted(post);

      await page.get('[data-test="add-copy"]').trigger('click');
      await settle(() => expect(noticeText(page)).toContain('no signal'));

      expect(await loadDraft(key)).toBeDefined();
    });

    // The Blazor page's AddCopyToExistingAsync never uploads the cover photo
    // to the existing book, so neither does this one; it says so instead.
    it('does not upload the cover photo to the existing book and says it was not used', async () => {
      await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
      const post = vi
        .fn()
        .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: taken }))
        .mockResolvedValueOnce(answer(201, { copyId: 3 }));
      const { page } = await conflicted(post);

      await page.get('[data-test="add-copy"]').trigger('click');
      await settle(async () => {
        expect(noticeText(page)).toContain('Added another copy of Dune.');
        await draftGone(photosKey)();
      });

      expect(noticeText(page)).toContain('The cover photo was not used');
      expect(post.mock.calls.map(([path]) => path)).toEqual(['/api/books', '/api/editions/{editionId}/copies']);
    });
  });
});

describe('AddBookPage lookups', () => {
  const found = {
    isbn: '9780441172719',
    title: 'Dune',
    author: 'Frank Herbert',
    publisher: 'Ace',
    datePrinted: '1973-10-12',
    datePrintedPrecision: 'Year',
  };
  const work = { workKey: '/works/1', title: 'Dune', author: 'Frank Herbert', firstPublishYear: 1965, isEdition: false };

  type Page = ReturnType<typeof mountPage>;

  async function lookUp(
    get: Parameters<typeof fakeClient>[1],
    until: (page: Page) => unknown,
    changes: Partial<AddBookForm> = {},
    lists?: PickerLists,
  ) {
    const page = await mountWithDraft(fakeClient(vi.fn(), get, lists), { title: '', authors: [], ...changes });
    await page.get('[data-test="look-up"]').trigger('click');
    await settle(() => until(page));
    return page;
  }

  it('fills the blanks from the match and shows the series message', async () => {
    const get = vi
      .fn()
      .mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: { message: 'Looks like part of Dune.' }, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="series-suggestion"]').exists()).toBe(true), { publisher: 'Mine' });

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect((page.get('[data-test="publisher"] input').element as HTMLInputElement).value).toBe('Mine');
    expect((page.get('[data-test="datePrinted"] input').element as HTMLInputElement).value).toBe('1973');
    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Looks like part of Dune.');
    expect(page.find('[data-test="use-series"]').exists()).toBe(false);
  });

  it('fills the ISBN from the address and looks it up on mount', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: null, subjectGenres: [] }));
    const page = await mountAt(fakeClient(vi.fn(), get), '?isbn=9780441172719');
    await settle(() => expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } }));
    await settle(() => expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune'));

    expect((page.get('[data-test="isbn"] input').element as HTMLInputElement).value).toBe('9780441172719');
  });

  it('keeps a saved draft untouched when the address carries an ISBN, and starts over only when asked', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Emma', authors: ['Jane Austen'] });
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: null, subjectGenres: [] }));
    const page = await mountAt(fakeClient(vi.fn(), get), '?isbn=9780441172719');
    await settle(() => expect(page.find('[data-test="pending-isbn"]').exists()).toBe(true));

    expect(get).not.toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', expect.anything());
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Emma');
    expect((page.get('[data-test="isbn"] input').element as HTMLInputElement).value).toBe('');
    expect(page.get('[data-test="pending-isbn"]').text()).toContain('9780441172719');

    await page.get('[data-test="start-with-isbn"]').trigger('click');
    await settle(() => expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune'));

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
    expect((page.get('[data-test="isbn"] input').element as HTMLInputElement).value).toBe('9780441172719');
    expect(page.find('[data-test="pending-isbn"]').exists()).toBe(false);
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
  });

  it('leaves a query value that is not an ISBN alone', async () => {
    const get = vi.fn();
    const page = await mountAt(fakeClient(vi.fn(), get), '?isbn=nope');
    await flushPromises();

    expect(get).not.toHaveBeenCalled();
    expect((page.get('[data-test="isbn"] input').element as HTMLInputElement).value).toBe('');
  });

  it('adds the genres the match fits to the ones already picked, and keeps those', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [2, 1, 7], match: found, seriesSuggestion: null, subjectGenres: [] }));
    await lookUp(get, (p) => expect(noticeText(p)).toContain('Prefilled from'), { genreIds: [7, 5] });

    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.genreIds).toEqual([7, 5, 2, 1]));
  });

  it('says where the form was prefilled from, shows the found cover and lets it be removed', async () => {
    const match = { ...found, source: 'Open Library', coverUrl: 'https://c/dune.jpg', description: 'A desert planet.', descriptionSource: 'OpenLibrary' };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match, seriesSuggestion: null, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="found-cover"]').exists()).toBe(true));

    expect(noticeText(page)).toBe('Prefilled from Open Library. Edit anything before saving.');
    const preview = page.get('[data-test="found-cover"] img');
    expect(preview.attributes('src')).toBe('https://c/dune.jpg');
    expect(preview.attributes('alt')).toBe('Cover found by the lookup');
    expect(page.get('[data-test="found-cover"] figcaption').text()).toBe('Cover preview');
    expect((page.get('[data-test="synopsis"] textarea').element as HTMLTextAreaElement).value).toBe('A desert planet.');

    await page.get('[data-test="remove-found-cover"]').trigger('click');
    await settle(() => expect(page.find('[data-test="found-cover"]').exists()).toBe(false));
  });

  it('shows the lookup subjects as chips, and a tap adds the genres a matched one fits', async () => {
    const subjectGenres = [
      { subject: 'Space opera fiction', genreIds: [2, 1] },
      { subject: 'Cookery', genreIds: [] },
    ];
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: null, subjectGenres }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="lookup-subjects"]').exists()).toBe(true), { genreIds: [7] });

    expect(page.get('[data-test="lookup-subjects"]').text()).toContain('Lookup returned (fuzzy-matched against the preset list):');
    const chips = page.findAll('[data-test="lookup-subject"]');
    expect(chips.map((c) => c.text())).toEqual(['Space opera fiction', 'Cookery']);

    await chips[1]!.trigger('click');
    await chips[0]!.trigger('click');
    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.genreIds).toEqual([7, 2, 1]));
  });

  it('shows no subjects when the lookup returned none', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: null, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(noticeText(p)).toContain('Prefilled from'));

    expect(page.find('[data-test="lookup-subjects"]').exists()).toBe(false);
  });

  it('offers to use the series a suggestion names and fills the series picker with it', async () => {
    const lists = { series: [{ id: 4, name: 'Dune Chronicles', type: 'Series' }], genres: [] };
    const suggestion = { seriesId: 4, seriesName: 'Dune Chronicles', reason: 'ApiMatchExisting', message: 'Part of Dune Chronicles.', suggestedOrder: 2 };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: suggestion, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="use-series"]').exists()).toBe(true), {}, lists);

    await page.get('[data-test="use-series"]').trigger('click');
    await settle(() => expect(page.find('[data-test="series-order"] input').exists()).toBe(true));

    expect((page.get('[data-test="series-order"] input').element as HTMLInputElement).value).toBe('2');
    expect(page.find('[data-test="series-suggestion"]').exists()).toBe(false);
    await settle(async () =>
      expect((await loadDraft<AddBookForm>(key))?.value).toMatchObject({ seriesId: 4, seriesName: 'Dune Chronicles', seriesOrder: '2' }),
    );
  });

  it('offers to use a new series the lookup found, by name', async () => {
    const suggestion = { seriesId: null, seriesName: 'Dune Chronicles', reason: 'ApiMatchNewSeries', message: 'New series: Dune Chronicles.', suggestedOrder: 1 };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: suggestion, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="use-series"]').exists()).toBe(true));

    await page.get('[data-test="use-series"]').trigger('click');

    await settle(async () =>
      expect((await loadDraft<AddBookForm>(key))?.value).toMatchObject({ seriesId: null, seriesName: 'Dune Chronicles', seriesOrder: '1' }),
    );
  });

  it('offers no "Use this" for a local guess, even one naming an existing series', async () => {
    const suggestion = { seriesId: 4, seriesName: 'Dune Chronicles', reason: 'AuthorMatch', message: 'This author has one series.', suggestedOrder: null };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: suggestion, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="series-suggestion"]').exists()).toBe(true));

    expect(page.find('[data-test="use-series"]').exists()).toBe(false);
  });

  it('shows the existing book with its add another copy action', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null, subjectGenres: [] }));
    const page = await lookUp(get, (p) => expect(p.find('[data-test="existing"]').exists()).toBe(true));

    expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');
  });

  it('says so when no book has that ISBN', async () => {
    const page = await lookUp(vi.fn().mockResolvedValue(answer(404, { title: 'Not found' })), (p) =>
      expect(noticeText(p)).toContain('No book found for that ISBN'),
    );

    expect(noticeText(page)).toContain('No book found for that ISBN');
  });

  it('puts a 400 on the ISBN field', async () => {
    const problem = { errors: { isbn: ['An ISBN has 10 or 13 characters.'] } };
    const page = await lookUp(vi.fn().mockResolvedValue(answer(400, problem)), (p) =>
      expect(p.get('[data-test="isbn"]').text()).toContain('An ISBN has 10 or 13 characters.'),
    );

    expect(page.get('[data-test="isbn"]').text()).toContain('An ISBN has 10 or 13 characters.');
  });

  it('keeps the draft and says there is no signal when the lookup cannot run', async () => {
    await lookUp(vi.fn().mockRejectedValue(new TypeError('Failed to fetch')), (p) =>
      expect(noticeText(p)).toContain('no signal'),
    );

    expect(await loadDraft(key)).toBeDefined();
  });

  it('lists search candidates and fills the form from the one picked', async () => {
    const get = vi
      .fn()
      .mockResolvedValueOnce(searched([work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockResolvedValueOnce(answer(200, { message: 'Part of the Dune series.' }));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune mess', authors: ['herbert'], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(2));
    expect(get).toHaveBeenCalledWith('/api/lookups/search', { params: { query: { title: 'dune mess', author: 'herbert' } } });
    const rows = page.findAll('[data-test="candidate"]');
    expect(rows[0]!.text()).toContain('Frank Herbert · 1965');

    await rows[1]!.trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await settle(() => expect(page.find('[data-test="series-suggestion"]').exists()).toBe(true));

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune Messiah');
    expect(page.get('[data-test="authors"]').text()).toContain('Frank Herbert');
    expect(page.get('[data-test="authors"]').text()).not.toContain('herbert,');
    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
    expect(get).toHaveBeenLastCalledWith('/api/lookups/series-suggestion', {
      params: { query: { title: 'Dune Messiah', author: 'Frank Herbert' } },
    });
    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Part of the Dune series.');
  });

  it('opens a candidate in place, keeps every row listed and closes it on a second tap', async () => {
    const detailed = { ...work, publishers: ['Ace'], earliestEditionYear: 1990, latestEditionYear: 1990, source: 'Trove' };
    const get = vi.fn().mockResolvedValueOnce(searched([detailed, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune', authors: [], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(2));
    expect(page.find('[data-test="candidate-details"]').exists()).toBe(false);

    const first = page.findAll('[data-test="candidate"]')[0]!;
    // The row wraps: the title is the row's own text, not Vuetify's truncating title.
    expect(first.classes()).toContain('text-wrap');
    expect(first.find('.v-list-item-title').exists()).toBe(false);
    await first.trigger('click');

    expect(page.findAll('[data-test="candidate"]')).toHaveLength(2);
    expect(first.attributes('aria-expanded')).toBe('true');
    const details = page.get('[data-test="candidate-details"]').text();
    expect(details).toContain('Publisher: Ace');
    expect(details).toContain('Year: 1990');
    expect(details).toContain('Source: Trove');

    await first.trigger('click');

    expect(page.find('[data-test="candidate-details"]').exists()).toBe(false);
    expect(first.attributes('aria-expanded')).toBe('false');
  });

  it('lists a new search with every row closed', async () => {
    const get = vi.fn().mockResolvedValue(searched([work]));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune', authors: [], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(1));
    await page.get('[data-test="candidate"]').trigger('click');
    expect(page.find('[data-test="candidate-details"]').exists()).toBe(true);

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(get).toHaveBeenCalledTimes(2));
    await flushPromises();

    expect(page.findAll('[data-test="candidate"]')).toHaveLength(1);
    expect(page.find('[data-test="candidate-details"]').exists()).toBe(false);
  });

  it('drops a series answer that arrives after a later pick', async () => {
    let answerFirst: (value: unknown) => void = () => undefined;
    const get = vi
      .fn()
      .mockResolvedValueOnce(searched([work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockReturnValueOnce(new Promise((resolve) => (answerFirst = resolve)))
      .mockResolvedValueOnce(searched([work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockResolvedValueOnce(answer(200, { message: 'Messiah is book 2 of Dune.' }));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune', authors: [], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(2));
    await page.findAll('[data-test="candidate"]')[0]!.trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(2));
    await page.findAll('[data-test="candidate"]')[1]!.trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await settle(() => expect(page.find('[data-test="series-suggestion"]').exists()).toBe(true));
    answerFirst(answer(200, { message: 'Dune is book 1 of Dune.' }));
    await flushPromises();
    await flushPromises();

    expect(page.get('[data-test="series-suggestion"]').text()).toContain('Messiah is book 2 of Dune.');
  });

  it('says the catalogues did not answer, rather than "no matches", and searches again on Try again', async () => {
    const get = vi
      .fn()
      .mockResolvedValueOnce(searched([], catalogueNames))
      .mockResolvedValueOnce(searched([work]));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'Dune', authors: ['Frank Herbert'], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.find('[data-test="catalogues-down"]').exists()).toBe(true));

    expect(page.get('[data-test="catalogues-down"]').text()).toContain("The catalogues didn't answer. Try again.");
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect(page.find('[data-test="candidate"]').exists()).toBe(false);

    await page.get('[data-test="try-again"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(1));

    expect(get).toHaveBeenCalledTimes(2);
    expect(get).toHaveBeenLastCalledWith('/api/lookups/search', { params: { query: { title: 'Dune', author: 'Frank Herbert' } } });
    expect(page.find('[data-test="catalogues-down"]').exists()).toBe(false);
  });

  it('still says "No matching books" when every catalogue answered and found nothing', async () => {
    const get = vi.fn().mockResolvedValue(searched([]));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'Dune', authors: [], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(noticeText(page)).toBe('No matching books were found.'));

    expect(page.find('[data-test="catalogues-down"]').exists()).toBe(false);
    expect(page.find('[data-test="catalogues-missing"]').exists()).toBe(false);
  });

  it('lists what was found and names the catalogue that did not answer', async () => {
    const get = vi.fn().mockResolvedValue(searched([work], ['Google Books']));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'Dune', authors: [], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(1));

    expect(page.find('[data-test="catalogues-down"]').exists()).toBe(false);
    expect(page.get('[data-test="catalogues-missing"]').text()).toContain(
      "Google Books didn't answer, so this list may be missing some books.",
    );
  });
});

describe('AddBookPage photo lookup', () => {
  const hints = { title: 'Dune', author: 'Frank Herbert', publisher: null, year: null, editionNumber: null };
  const candidate = (title: string) => ({ workKey: `/works/${title}`, title, author: 'Frank Herbert', firstPublishYear: 1965, isEdition: false });
  const noReading = { authors: [], contributors: [], isReferenceWork: false, genreHint: null };
  const lookup = { existing: null, isbnMatch: null, candidates: [candidate('Dune')], hints, asksYear: true, asksFormat: true, reading: noReading, isbnMatchGenreIds: [], referenceGenreIds: [], answeredCatalogues: ['Open Library'], failedCatalogues: [] };

  interface Setup {
    found?: Record<string, unknown>;
    cover?: Blob | null;
    genres?: unknown[];
    get?: Parameters<typeof fakeClient>[1];
  }

  // `rank` answers the re-rank requests in the order they are made.
  async function photoPage(
    rank: (call: number) => unknown,
    reading: unknown = noReading,
    changes: Partial<AddBookForm> = {},
    setup: Setup = {},
  ) {
    await saveDraft(photosKey, { lookup: [await storedCover()], cover: setup.cover ?? null });
    let ranks = 0;
    const post = vi.fn((path: string) =>
      path === '/api/lookups/photo/rank'
        ? Promise.resolve(rank(++ranks))
        : Promise.resolve(answer(200, { ...lookup, ...setup.found, reading })),
    );
    const page = await mountWithDraft(fakeClient(post as never, setup.get ?? vi.fn(), { series: [], genres: setup.genres ?? [] }), changes);
    await settle(() => expect(page.find('[data-test="read-photos"]').exists()).toBe(true));
    await page.get('[data-test="read-photos"]').trigger('click');
    await settle(() => expect(post).toHaveBeenCalledWith('/api/lookups/photo', expect.anything()));
    await flushPromises();
    const ranked = () => post.mock.calls.filter(([path]) => path === '/api/lookups/photo/rank').length;
    const titles = () => page.findAll('[data-test="candidate"]').map((row) => row.text());
    return { page, post, ranked, titles };
  }

  const noneOfThese = (page: ReturnType<typeof mountPage>) => page.get('[data-test="none-of-these"]').trigger('click');
  const cover = async () => (await loadDraft<{ cover: Blob | null }>(photosKey))?.value.cover;

  it('does not fill the authors from the reading until "None of these", then fills only the blanks', async () => {
    const reading = {
      ...noReading,
      title: 'Dune',
      publisher: 'Ace',
      year: 1990,
      editionNumber: 2,
      authors: ['Ann', 'Bo'],
      contributors: [{ name: 'Ed Itor', role: 'Editor' }],
    };
    const { page, post } = await photoPage(() => answer(200, []), reading, { title: 'Mine', authors: [], isbn: '' });

    expect(page.find('[data-test="contributor"]').exists()).toBe(false);
    expect(page.get('[data-test="authors"]').text()).not.toContain('Ann');

    await noneOfThese(page);
    await flushPromises();

    expect(noticeText(page)).toBe('Prefilled from the photo. Review the form, then save.');
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Mine');
    expect((page.get('[data-test="publisher"] input').element as HTMLInputElement).value).toBe('Ace');
    expect((page.get('[data-test="datePrinted"] input').element as HTMLInputElement).value).toBe('1990');
    expect((page.get('[data-test="editionNumber"] input').element as HTMLInputElement).value).toBe('2');
    expect(page.get('[data-test="authors"]').text()).toContain('Bo');
    expect(page.get('[data-test="contributor"]').text()).toContain('Ed Itor (Editor)');
    expect(page.find('[data-test="photo-answers"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);

    await save(page, () => expect(post.mock.calls.some(([path]) => path === '/api/books')).toBe(true));
    await settle(draftGone(photosKey));
    const body = (post.mock.calls.find(([path]) => path === '/api/books') as unknown as [string, { body: CreateBookRequest }])[1].body;
    expect(body.work).toMatchObject({ authors: ['Ann', 'Bo'], contributors: [{ name: 'Ed Itor', role: 'Editor' }] });
  });

  it('shows what was read from the photo above the candidates', async () => {
    const reading = { ...noReading, title: 'Dune', subtitle: 'A novel', publisher: 'Ace', year: 1990, authors: ['Frank Herbert'] };
    const { page } = await photoPage(() => answer(200, [candidate('Dune')]), reading);

    expect(page.get('[data-test="photo-reading"]').text()).toBe('Read from the photo: Dune: A novel; by Frank Herbert; Ace, 1990');
    expect(page.html().indexOf('data-test="photo-reading"')).toBeLessThan(page.html().indexOf('data-test="candidates"'));
  });

  it('shows what was read from the photo when there are no candidates', async () => {
    const { page } = await photoPage(() => answer(200, []), { ...noReading, title: 'Dune' }, {}, { found: { candidates: [] } });

    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
    expect(page.get('[data-test="photo-reading"]').text()).toBe('Read from the photo: Dune');
  });

  it('keeps the authors already typed through "None of these"', async () => {
    const { page } = await photoPage(() => answer(200, []), { ...noReading, authors: ['Ann'] }, { authors: ['Typed'] });
    await noneOfThese(page);
    await flushPromises();

    expect(page.get('[data-test="authors"]').text()).toContain('Typed');
    expect(page.get('[data-test="authors"]').text()).not.toContain('Ann');
  });

  it('clears the staged photos and the cover photo when the photo lookup finds the book already in the library', async () => {
    const { page } = await photoPage(() => answer(200, []), noReading, {}, { found: { existing: existingMatch }, cover: await storedCover() });

    expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');
    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);
    await settle(draftGone(photosKey));
  });

  it('replaces the typed authors with the picked candidate\'s, not the reading\'s', async () => {
    const { page } = await photoPage(() => answer(200, []), { ...noReading, authors: ['Ann'] }, { authors: ['Typed'] });
    await page.get('[data-test="candidate"]').trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await settle(() => expect(page.get('[data-test="authors"]').text()).toContain('Frank Herbert'));

    expect(page.get('[data-test="authors"]').text()).not.toContain('Typed');
    expect(page.get('[data-test="authors"]').text()).not.toContain('Ann');
  });

  it('shows "None of these" when nothing matched, and fills the format answered', async () => {
    const { page } = await photoPage(() => answer(200, []), { ...noReading, title: 'Dune' }, { title: '' }, { found: { candidates: [] } });

    expect(noticeText(page)).toContain('Choose "None of these"');
    page.findComponent<typeof VSelect>('[data-test="photo-format"]').vm.$emit('update:modelValue', 'Hardcover');
    await noneOfThese(page);
    await flushPromises();

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect(page.findComponent<typeof VSelect>('[data-test="format"]').props('modelValue')).toBe('Hardcover');
  });

  it('says the catalogues did not answer after a photo, and Try again searches by the hints without reading the photo again', async () => {
    const get = vi.fn().mockResolvedValue(searched([candidate('Dune')]));
    const failedFound = {
      candidates: [], answeredCatalogues: [], failedCatalogues: catalogueNames, asksYear: false, asksFormat: false,
    };
    const { page, post, ranked } = await photoPage(() => answer(200, [candidate('Dune')]), noReading, {}, { found: failedFound, get });

    expect(page.get('[data-test="catalogues-down"]').text()).toContain("The catalogues didn't answer. Try again.");
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-year"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-format"]').exists()).toBe(false);

    await page.get('[data-test="try-again"]').trigger('click');
    await settle(() => expect(page.findAll('[data-test="candidate"]')).toHaveLength(1));

    expect(get).toHaveBeenCalledWith('/api/lookups/search', { params: { query: { title: 'Dune', author: 'Frank Herbert' } } });
    expect(post.mock.calls.filter(([path]) => path === '/api/lookups/photo')).toHaveLength(1);
    expect(page.find('[data-test="catalogues-down"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-year"]').exists()).toBe(true);
    expect(page.find('[data-test="photo-format"]').exists()).toBe(true);

    const before = ranked();
    await page.get('[data-test="photo-year"] input').setValue('1965');
    await settle(() => expect(ranked()).toBe(before + 1));
  });

  it('keeps the photo candidates and names the catalogue that did not answer', async () => {
    const found = { answeredCatalogues: ['Open Library'], failedCatalogues: ['Google Books'] };
    const { page } = await photoPage(() => answer(200, []), noReading, {}, { found });

    expect(page.findAll('[data-test="candidate"]')).toHaveLength(1);
    expect(page.get('[data-test="catalogues-missing"]').text()).toContain("Google Books didn't answer");
  });

  it('clears the match, the staged photos and the message on Cancel', async () => {
    const { page } = await photoPage(() => answer(200, []));

    await page.get('[data-test="cancel-photo-match"]').trigger('click');
    await settle(draftGone(photosKey));

    expect(page.find('[data-test="photo-answers"]').exists()).toBe(false);
    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
  });

  it('holds the first photo as the cover when a match finishes and no cover was chosen or found', async () => {
    const { page } = await photoPage(() => answer(200, []));

    await page.get('[data-test="candidate"]').trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await settle(async () => expect((await cover())?.size).toBe(1));

    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);
    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
  });

  it('keeps a cover photo already chosen when a match finishes', async () => {
    const { page } = await photoPage(() => answer(200, []), noReading, {}, { cover: await new Response('chosen').blob() });
    await noneOfThese(page);

    await settle(async () => expect((await cover())?.size).toBe(6));
  });

  it('does not take the photo as the cover when the form already has a found cover', async () => {
    const { page } = await photoPage(() => answer(200, []), noReading, { coverUrl: 'https://covers.test/a.jpg' });
    await noneOfThese(page);

    await settle(draftGone(photosKey));
  });

  it('sets the Reference status and picks the hinted genre of a reference work', async () => {
    const reading = { ...noReading, isReferenceWork: true, genreHint: 'dictionary' };
    const genres = [{ id: 9, name: 'Dictionary', parentGenreId: 1, parentName: 'Reference' }];
    const { page, post } = await photoPage(() => answer(200, []), reading, {}, { genres, found: { referenceGenreIds: [9] } });

    await noneOfThese(page);
    await flushPromises();
    await save(page, () => expect(post.mock.calls.some(([path]) => path === '/api/books')).toBe(true));
    await settle(draftGone(photosKey));

    const body = (post.mock.calls.find(([path]) => path === '/api/books') as unknown as [string, { body: CreateBookRequest }])[1].body;
    expect(body.work).toMatchObject({ genreIds: [9] });
    expect(JSON.stringify(body)).toContain('Reference');
  });

  it('adds the genres an ISBN match fits, and a reference work\'s hinted genres, to the picked ones', async () => {
    const reading = { ...noReading, isReferenceWork: true, genreHint: 'dictionary' };
    const isbnMatch = { isbn: '9780441172719', title: 'Dune', source: 'Open Library', genreCandidates: [] };
    const found = { isbnMatch, isbnMatchGenreIds: [3, 1], referenceGenreIds: [9, 8] };
    await photoPage(() => answer(200, []), reading, { genreIds: [3, 5] }, { found });

    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.genreIds).toEqual([3, 5, 1, 9, 8]));
  });

  it('does not add a reference work\'s hinted genres to a collection', async () => {
    const reading = { ...noReading, isReferenceWork: true, genreHint: 'dictionary' };
    const isbnMatch = { isbn: '9780441172719', title: 'Dune', source: 'Open Library', genreCandidates: [] };
    let reply: (value: unknown) => void = () => {};
    const post = vi.fn(() => new Promise((resolve) => { reply = resolve; }));
    await saveDraft(photosKey, { lookup: [await storedCover()], cover: null });
    const page = await mountWithDraft(fakeClient(post as never, vi.fn(), { series: [], genres: [] }), { genreIds: [3] });
    await settle(() => expect(page.find('[data-test="read-photos"]').exists()).toBe(true));
    await page.get('[data-test="read-photos"]').trigger('click');
    await settle(() => expect(post).toHaveBeenCalledWith('/api/lookups/photo', expect.anything()));

    // Switched to a collection while the photo was still being read.
    await page.get('[data-test="collection"] input').setValue(true);
    reply(answer(200, { ...lookup, isbnMatch, reading, referenceGenreIds: [9, 8] }));
    await flushPromises();

    await settle(async () => expect((await loadDraft<AddBookForm>(key))?.value.status).toBe('Reference'));
    expect((await loadDraft<AddBookForm>(key))?.value.genreIds).toEqual([3]);
  });

  it('applies an ISBN match with one Prefilled line, stages no more photos and holds the first as the cover', async () => {
    const isbnMatch = { isbn: '9780441172719', title: 'Dune', source: 'Open Library', genreCandidates: [] };
    const { page } = await photoPage(() => answer(200, []), noReading, { title: '' }, { found: { isbnMatch } });

    expect(noticeText(page)).toBe('Prefilled from Open Library. Review the form, then save.');
    expect(page.findAll('[data-test="notice"]')).toHaveLength(1);
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);
    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
    await settle(async () => expect((await cover())?.size).toBe(1));
  });

  it('removes a contributor chip', async () => {
    const reading = { authors: [], contributors: [{ name: 'Ed Itor', role: 'Editor' }, { name: 'Tran Slator', role: 'Translator' }] };
    const { page } = await photoPage(() => answer(200, []), reading);
    await noneOfThese(page);
    await flushPromises();

    await page.get('[data-test="contributor"] .v-chip__close').trigger('click');

    await settle(() => expect(page.findAll('[data-test="contributor"]')).toHaveLength(1));
    expect(page.get('[data-test="contributor"]').text()).toContain('Tran Slator');
  });

  it('re-ranks only once the year is whole', async () => {
    const { page, ranked } = await photoPage(() => answer(200, [candidate('Dune')]));

    await page.get('[data-test="photo-year"] input').setValue('196');
    await flushPromises();
    expect(ranked()).toBe(0);

    await page.get('[data-test="photo-year"] input').setValue('1965');
    await settle(() => expect(ranked()).toBe(1));
  });

  it('drops a re-rank reply that arrives after a newer request started', async () => {
    let older: (value: unknown) => void = () => undefined;
    const { page, titles } = await photoPage((call) =>
      call === 1 ? new Promise((resolve) => (older = resolve)) : answer(200, [candidate('Newer')]),
    );

    await page.get('[data-test="photo-year"] input').setValue('1965');
    await page.get('[data-test="photo-year"] input').setValue('1966');
    await settle(() => expect(titles()[0]).toContain('Newer'));
    older(answer(200, [candidate('Older')]));
    await flushPromises();
    await flushPromises();

    expect(titles()[0]).toContain('Newer');
  });

  it('forgets the year and format answers when a new lookup starts', async () => {
    const { page, post } = await photoPage(() => answer(200, [candidate('Dune')]));
    await page.get('[data-test="photo-year"] input').setValue('1965');
    page.findComponent<typeof VSelect>('[data-test="photo-format"]').vm.$emit('update:modelValue', 'Hardcover');
    await settle(() => expect(post.mock.calls.length).toBeGreaterThan(2));

    await page.get('[data-test="read-photos"]').trigger('click');
    await settle(() => expect(page.find('[data-test="photo-year"]').exists()).toBe(true));

    expect((page.get('[data-test="photo-year"] input').element as HTMLInputElement).value).toBe('');
    expect(page.findComponent<typeof VSelect>('[data-test="photo-format"]').props('modelValue')).toBeNull();
  });

  it('shows no error for a re-rank request a newer one replaced', async () => {
    let failOlder: (reason: unknown) => void = () => undefined;
    const { page, titles } = await photoPage((call) =>
      call === 1 ? new Promise((_, reject) => (failOlder = reject)) : answer(200, [candidate('Newer')]),
    );
    await page.get('[data-test="photo-year"] input').setValue('1965');
    await page.get('[data-test="photo-year"] input').setValue('1966');
    await settle(() => expect(titles()[0]).toContain('Newer'));
    failOlder(new Error('network'));
    await flushPromises();
    await flushPromises();

    expect(page.text()).not.toContain('the lookup could not run');
    expect(titles()[0]).toContain('Newer');
  });
});

describe('AddBookPage staged photos', () => {
  async function stagedPage(count: number) {
    const photos = await Promise.all(Array.from({ length: count }, () => storedCover()));
    await saveDraft(photosKey, { lookup: photos, cover: null });
    const page = mountPage(fakeClient(vi.fn()));
    await settle(() => expect(page.findAll('[data-test="photo-thumbnail"]')).toHaveLength(count));
    return page;
  }

  it('adds photos taken with the in-page camera, up to the limit', async () => {
    const page = await stagedPage(3);
    const buttons = page.findAllComponents(PhotoSourceButtons)[0]!;

    buttons.vm.$emit('captured', new Blob(['one']));
    buttons.vm.$emit('captured', new Blob(['two']));
    await settle(() => expect(page.get('[data-test="photo-count"]').text()).toBe('4 of 4 photos'));

    expect(page.text()).toContain('Up to 4 photos can be read at once.');
  });

  it('shows a thumbnail with its own Remove button for each photo, and the count', async () => {
    const page = await stagedPage(2);

    expect(page.get('[data-test="photo-count"]').text()).toBe('2 of 4 photos');
    expect(page.findAll('[data-test="photo-thumbnail"] img').map((img) => img.attributes('src'))).toHaveLength(2);
  });

  it('removes one photo and revokes only its object URL', async () => {
    const page = await stagedPage(2);

    await page.findAll('[data-test="remove-photo"]')[0]!.trigger('click');

    await settle(() => expect(page.findAll('[data-test="photo-thumbnail"]')).toHaveLength(1));
    expect(revokeObjectURL).toHaveBeenCalledTimes(1);
    expect(page.get('[data-test="photo-count"]').text()).toBe('1 of 4 photos');
  });

  it('revokes the object URLs when the photos are cleared and when the page goes', async () => {
    const page = await stagedPage(2);
    await page.get('[data-test="clear-photos"]').trigger('click');
    await settle(() => expect(page.find('[data-test="photo-thumbnail"]').exists()).toBe(false));
    expect(revokeObjectURL).toHaveBeenCalledTimes(2);

    const another = await stagedPage(1);
    revokeObjectURL.mockClear();
    another.unmount();
    expect(revokeObjectURL).toHaveBeenCalledTimes(1);
  });
});

describe('AddBookPage credits and authors', () => {
  it('shows two credits with the same name and role as two chips', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    const twice = { name: 'Ed Itor', role: 'Editor' } as const;
    const page = await mountWithDraft(fakeClient(vi.fn()), { contributors: [twice, twice] });

    expect(page.findAll('[data-test="contributor"]')).toHaveLength(2);
    expect(warn).not.toHaveBeenCalledWith(expect.stringContaining('Duplicate keys'), expect.anything());
    warn.mockRestore();
  });

  it('searches with the first author only', async () => {
    const get = vi.fn().mockResolvedValue(searched([]));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { authors: ['Frank Herbert', 'Brian Herbert'], isbn: '' });

    await page.get('[data-test="search"]').trigger('click');

    await settle(() =>
      expect(get).toHaveBeenCalledWith('/api/lookups/search', { params: { query: { title: 'Dune', author: 'Frank Herbert' } } }),
    );
  });

  it('keeps an author typed but not confirmed with Enter once the field loses focus, and sends it on save', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7 }));
    const page = mount(AddBookPage, {
      props: { client: fakeClient(post) },
      global: { plugins: [emptyRouter(), createBookcaseVuetify()] },
      attachTo: document.body,
    });
    await flushPromises();
    await page.get('[data-test="title"] input').setValue('Dune');
    const input = page.get('[data-test="authors"] input');

    (input.element as HTMLInputElement).focus();
    await input.setValue('Frank Herbert');
    (page.get('[data-test="title"] input').element as HTMLInputElement).focus();
    await flushPromises();
    expect(page.get('[data-test="authors"]').text()).toContain('Frank Herbert');
    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.work).toMatchObject({ authors: ['Frank Herbert'] });
    page.unmount();
  });
});

describe('AddBookPage as a collection', () => {
  const rows = [
    { ...emptyRow(), title: 'Dune', authors: ['Frank Herbert'], firstPublished: '1965' },
    { ...emptyRow(), title: 'Emma', authors: ['Jane Austen'] },
  ];
  const created = answer(201, { bookId: 7, wishlistMessage: null });

  async function collectionPage(post: ReturnType<typeof vi.fn>, get = vi.fn()) {
    return mountWithDraft(fakeClient(post, get), { isCollection: true, rows });
  }

  async function flip(page: ReturnType<typeof mountPage>, on: boolean) {
    await page.get('[data-test="collection"] input').setValue(on);
    await flushPromises();
  }

  it('shows a row for each work, and no single-work fields, photo lookup or title-and-author search', async () => {
    const page = await collectionPage(vi.fn());

    expect(page.findAll('[data-test="row-title"] input').map((input) => (input.element as HTMLInputElement).value)).toEqual([
      'Dune',
      'Emma',
    ]);
    expect(page.find('[data-test="authors"]').exists()).toBe(false);
    expect(page.find('[data-test="subtitle"]').exists()).toBe(false);
    expect(page.find('[data-test="photo-lookup"]').exists()).toBe(false);
    expect(page.find('[data-test="cover-photo-take"]').exists()).toBe(true);
  });

  it('starts with one row, without a remove button, when the switch is turned on', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();
    await flip(page, true);

    expect(page.findAll('[data-test="collection-row"]')).toHaveLength(1);
    expect(page.find('[data-test="remove-row"]').exists()).toBe(false);

    await page.get('[data-test="add-row"]').trigger('click');
    await page.get('[data-test="remove-row"]').trigger('click');

    expect(page.findAll('[data-test="collection-row"]')).toHaveLength(1);

    await flip(page, false);

    expect(page.find('[data-test="photo-lookup"]').exists()).toBe(true);
    expect(page.find('[data-test="authors"]').exists()).toBe(true);
    expect(page.find('[data-test="search"]').exists()).toBe(true);
  });

  it('sends the collection with no single work', async () => {
    const post = vi.fn().mockResolvedValue(created);
    const page = await collectionPage(post);

    await save(page, () => expect(post).toHaveBeenCalled());

    const body = post.mock.calls[0]![1].body;
    expect(body.work).toBeNull();
    expect(body.collection).toMatchObject({
      singleAuthor: false,
      rows: [
        { attachedWorkId: null, title: 'Dune', authors: ['Frank Herbert'], firstPublished: '1965' },
        { title: 'Emma', authors: ['Jane Austen'] },
      ],
    });
  });

  it('sends the shared authors once the same-author switch is on', async () => {
    const post = vi.fn().mockResolvedValue(created);
    const page = await collectionPage(post);

    await page.get('[data-test="single-author"] input').setValue(true);
    await flushPromises();

    expect(page.find('[data-test="row-authors"]').exists()).toBe(false);
    expect(page.get('[data-test="shared-authors"]').text()).toContain('Frank Herbert');

    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.collection).toMatchObject({
      singleAuthor: true,
      sharedAuthors: ['Frank Herbert', 'Jane Austen'],
      rows: [{ authors: null }, { authors: null }],
    });
  });

  it('keeps the switch and the rows in the draft', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();
    await flip(page, true);
    await page.get('[data-test="row-title"] input').setValue('Dune');
    await page.get('[data-test="add-row"]').trigger('click');

    await settle(async () => {
      const draft = (await loadDraft<AddBookForm>(key))?.value;
      expect(draft?.isCollection).toBe(true);
      expect(draft?.rows.map((row) => row.title)).toEqual(['Dune', '']);
    });

    const again = mountPage(fakeClient(vi.fn()));
    await settle(() => expect(again.find('[data-test="draft-restored"]').exists()).toBe(true));

    expect(again.findAll('[data-test="collection-row"]')).toHaveLength(2);
    expect((again.get('[data-test="row-title"] input').element as HTMLInputElement).value).toBe('Dune');
  });

  it('shows a server error on the row field it names', async () => {
    const errors = { 'collection.rows[1].firstPublished': ['Could not read that date.'], body: ['Odd.'] };
    const post = vi.fn().mockResolvedValue(answer(400, { errors }));
    const page = await collectionPage(post);

    await save(page, () => expect(page.findAll('[data-test="collection-row"]')[1]!.text()).toContain('Could not read that date.'));

    expect(page.findAll('[data-test="collection-row"]')[0]!.text()).not.toContain('Could not read that date.');
    expect(page.get('[data-test="general-error"]').text()).toBe('Odd.');
  });

  describe('removing a row', () => {
    const three = [...rows, { ...emptyRow(), title: 'Persuasion' }];

    async function threeRowPage(post: ReturnType<typeof vi.fn>, get = vi.fn()) {
      return mountWithDraft(fakeClient(post, get), { isCollection: true, rows: three });
    }

    it('starts no works search for the row that moves up', async () => {
      const get = vi.fn().mockResolvedValue(answer(200, []));
      const page = await threeRowPage(vi.fn(), get);
      vi.useFakeTimers();
      try {
        await page.findAll('[data-test="remove-row"]')[0]!.trigger('click');
        await vi.advanceTimersByTimeAsync(300);
      } finally {
        vi.useRealTimers();
      }

      expect(page.findAll('[data-test="row-title"] input').map((input) => (input.element as HTMLInputElement).value)).toEqual([
        'Emma',
        'Persuasion',
      ]);
      expect(get).not.toHaveBeenCalledWith('/api/works/search', expect.anything());
    });

    it('keeps a server error on the row it was reported for', async () => {
      const errors = { 'collection.rows[2].firstPublished': ['Could not read that date.'] };
      const page = await threeRowPage(vi.fn().mockResolvedValue(answer(400, { errors })));

      await save(page, () => expect(page.findAll('[data-test="collection-row"]')[2]!.text()).toContain('Could not read that date.'));
      await page.findAll('[data-test="remove-row"]')[0]!.trigger('click');

      const left = page.findAll('[data-test="collection-row"]');
      expect(left).toHaveLength(2);
      expect(left[0]!.text()).not.toContain('Could not read that date.');
      expect(left[1]!.text()).toContain('Could not read that date.');
    });

    it('sends no row id', async () => {
      const post = vi.fn().mockResolvedValue(created);
      const page = await threeRowPage(post);

      await save(page, () => expect(post).toHaveBeenCalled());

      for (const row of post.mock.calls[0]![1].body.collection.rows) expect(row).not.toHaveProperty('id');
    });
  });

  it('attaches an existing work found by the title and sends it by id', async () => {
    const found = { id: 9, title: 'Dune', subtitle: null, authorName: 'Frank Herbert', firstPublishedYear: 1965, bookCount: 2 };
    const get = vi.fn().mockResolvedValue(answer(200, [found]));
    const post = vi.fn().mockResolvedValue(created);
    const page = await collectionPage(post, get);

    await page.get('[data-test="row-title"] input').setValue('Du');
    await settle(() => expect(page.find('[data-test="row-suggestion"]').exists()).toBe(true));

    expect(get).toHaveBeenCalledWith('/api/works/search', { params: { query: { q: 'Du' } } });

    await page.get('[data-test="row-suggestion"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="attached"]').text()).toContain('Dune by Frank Herbert');

    await save(page, () => expect(post).toHaveBeenCalled());

    expect(post.mock.calls[0]![1].body.collection.rows[0]).toMatchObject({ attachedWorkId: 9, title: null, authors: null });
  });

  it('searches by title for a collection and keeps its rows and authors when a candidate is picked', async () => {
    const candidate = { workKey: '/works/1', title: 'Great Stories', author: 'Someone Else', firstPublishYear: 1965, isEdition: false };
    const get = vi.fn((path: string) =>
      Promise.resolve(path === '/api/lookups/search' ? searched([candidate]) : answer(404, {})),
    );
    const page = await collectionPage(vi.fn(), get);

    await page.get('[data-test="search"]').trigger('click');
    await settle(() => expect(page.find('[data-test="candidate"]').exists()).toBe(true));
    await page.get('[data-test="candidate"]').trigger('click');
    await page.get('[data-test="use-candidate"]').trigger('click');
    await flushPromises();

    await settle(async () => {
      const draft = (await loadDraft<AddBookForm>(key))?.value;
      expect(draft).toMatchObject({ title: 'Great Stories', authors: ['Frank Herbert'] });
      expect(draft?.rows.map((row) => row.title)).toEqual(['Dune', 'Emma']);
    });
  });
});

describe('AddBookPage chrome', () => {
  const inBody = (test: string) => document.body.querySelector<HTMLElement>(`[data-test="${test}"]`);

  // Vuetify positions an open dialog from the visual viewport, which jsdom lacks.
  beforeEach(() => {
    vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  async function pageWithDraft(client: never) {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const page = mount(AddBookPage, { props: { client }, attachTo: document.body, global: { plugins: [emptyRouter(), createBookcaseVuetify()] } });
    await settle(() => expect(page.find('[data-test="draft-restored"]').exists()).toBe(true));
    return page;
  }

  it('links the existing book from the already-in-the-library warning', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null, subjectGenres: [] }));
    const page = mountPage(fakeClient(vi.fn(), get));
    await page.get('[data-test="isbn"] input').setValue('9780441172719');
    await page.get('[data-test="look-up"]').trigger('click');
    await settle(() => expect(page.find('[data-test="existing"]').exists()).toBe(true));

    // The Vue Book detail page, inside this app.
    expect(page.get('[data-test="view-existing"]').attributes('href')).toBe('/app/books/7');
  });

  it('links the saved book from the saved message, and drops the link when the next lookup starts', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 42, wishlistMessage: null }));
    const get = vi.fn().mockResolvedValue(answer(404, {}));
    const page = await mountWithDraft(fakeClient(post, get));
    await page.get('[data-test="add-another"] input').setValue(true);
    await save(page, () => expect(page.find('[data-test="view-saved"]').exists()).toBe(true));

    expect(page.get('[data-test="view-saved"]').attributes('href')).toBe('/app/books/42');

    await page.get('[data-test="isbn"] input').setValue('9780441172719');
    await page.get('[data-test="look-up"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="view-saved"]').exists()).toBe(false);
  });

  it('asks before cancelling a started form, keeps it on no and discards it on yes', async () => {
    const page = await pageWithDraft(fakeClient(vi.fn()));

    await page.get('[data-test="cancel"]').trigger('click');
    await settle(() => expect(inBody('cancel-dialog')).not.toBeNull());
    inBody('keep-draft')!.click();
    await flushPromises();

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect(await loadDraft(key)).toBeDefined();

    await page.get('[data-test="cancel"]').trigger('click');
    await settle(() => expect(inBody('confirm-cancel')).not.toBeNull());
    inBody('confirm-cancel')!.click();
    await settle(async () => {
      expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
      await draftGone(key)();
    });
    page.unmount();
  });

  it('resets an untouched form on cancel without asking', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();

    await page.get('[data-test="cancel"]').trigger('click');
    await flushPromises();

    expect(document.body.querySelector('[data-test="cancel-dialog"]')).toBeNull();
  });

  it('opens the help dialog from the header', async () => {
    const page = await pageWithDraft(fakeClient(vi.fn()));

    await page.get('[aria-label="Help"]').trigger('click');
    await settle(() => expect(inBody('help-dialog')).not.toBeNull());

    expect(inBody('help-dialog')!.textContent).toContain('For a compendium');
    page.unmount();
  });

  it('pairs the short fields in rows on a desktop, each showing its hint before focus', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();

    const column = (field: string) => page.get(`[data-test="${field}"]`).element.closest('.v-col')!.className;
    expect(column('title')).toContain('v-col--cols-12');
    expect(column('title')).toContain('v-col--cols-md-12');
    for (const field of ['workTitle', 'subtitle', 'publisher', 'firstPublished', 'datePrinted', 'editionNumber', 'format', 'category']) {
      expect(column(field)).toContain('v-col--cols-md-6');
    }
    for (const field of ['status', 'rating', 'copyCondition']) {
      expect(column(field)).toContain('v-col--cols-md-4');
    }
    expect(page.get('[data-test="title"]').text()).toContain("For a single-work book this mirrors the work's title.");
    expect(page.get('[data-test="publisher"]').text()).toContain('Pick an existing publisher, or type a new one');
    expect(page.get('[data-test="datePrinted"]').text()).toContain('1973, 1973-10 or 1973-10-12');
    expect(page.get('[data-test="editionNumber"]').text()).toContain('1 for a first edition');
    expect(page.get('[data-test="default-cover-url"]').text()).toContain('an https image address');
  });

  it('puts Save book, Cancel and Add another? in one row', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await flushPromises();

    const actions = page.get('[data-test="actions"]');
    const order = actions.findAll('[data-test]').map((item) => item.attributes('data-test'));
    expect(order).toEqual(['save', 'cancel', 'add-another']);
    expect(actions.get('[data-test="save"]').text()).toBe('Save book');
  });

  it('shows the synopsis hint and counter, and the series hints', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()), { seriesId: 4, seriesName: 'Dune' });

    const synopsis = page.get('[data-test="synopsis"]');
    expect(synopsis.text()).toContain('What the work is about. A lookup fills it in; edit it or leave it blank.');
    expect(synopsis.text()).toContain('0 / 4000');
    expect(synopsis.get('textarea').attributes('maxlength')).toBe('4000');
    expect(page.get('[data-test="series"]').text()).toContain('Pick an existing series, or choose the');
    expect(page.get('[data-test="series-order"]').text()).toContain("Whole number, or '4.5' for an interquel.");
  });

  it('links to the series a suggestion names and hides the suggestion when dismissed', async () => {
    const suggestion = { seriesId: 4, seriesName: 'Dune Chronicles', reason: 'AuthorMatch', message: 'This author has one series.', suggestedOrder: null };
    const found = { isbn: '9780441172719', title: 'Dune', author: 'Frank Herbert', publisher: 'Ace', datePrinted: '1973', datePrintedPrecision: 'Year' };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: suggestion, subjectGenres: [] }));
    const page = mountPage(fakeClient(vi.fn(), get));
    await page.get('[data-test="isbn"] input').setValue('9780441172719');
    await page.get('[data-test="look-up"]').trigger('click');
    await settle(() => expect(page.find('[data-test="series-suggestion"]').exists()).toBe(true));

    const viewSeries = page.get('[data-test="view-series"]');
    // A new tab, so the half-filled form survives.
    expect(viewSeries.attributes()).toMatchObject({
      href: '/app/series/4',
      target: '_blank',
      'aria-label': 'View series, opens in a new tab',
    });
    expect(viewSeries.find('.v-icon').exists()).toBe(true);

    await page.get('[data-test="dismiss-series"]').trigger('click');

    expect(page.find('[data-test="series-suggestion"]').exists()).toBe(false);
  });

  it('offers no series link for a suggestion with no series id', async () => {
    const suggestion = { seriesId: null, seriesName: 'Dune Chronicles', reason: 'ApiMatchNewSeries', message: 'New series.', suggestedOrder: 1 };
    const found = { isbn: '9780441172719', title: 'Dune', author: 'Frank Herbert', publisher: 'Ace', datePrinted: '1973', datePrintedPrecision: 'Year' };
    const get = vi.fn().mockResolvedValue(answer(200, { existing: null, matchedGenreIds: [], match: found, seriesSuggestion: suggestion, subjectGenres: [] }));
    const page = mountPage(fakeClient(vi.fn(), get));
    await page.get('[data-test="isbn"] input').setValue('9780441172719');
    await page.get('[data-test="look-up"]').trigger('click');
    await settle(() => expect(page.find('[data-test="series-suggestion"]').exists()).toBe(true));

    expect(page.find('[data-test="view-series"]').exists()).toBe(false);
  });

  describe('fields beside the lookup', () => {
    const postedBody = (post: ReturnType<typeof vi.fn>) => post.mock.calls[0]![1].body as CreateBookRequest;
    const savedPost = () => vi.fn().mockResolvedValue(answer(201, { bookId: 42, wishlistMessage: null }));

    it('hides the ISBN field under the no-ISBN switch, keeps the search, and sends a null ISBN', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post));

      await page.get('[data-test="no-isbn"] input').setValue(true);

      expect(page.find('[data-test="isbn"]').exists()).toBe(false);
      expect(page.find('[data-test="look-up"]').exists()).toBe(false);
      expect(page.find('[data-test="search"]').exists()).toBe(true);

      await save(page, () => expect(post).toHaveBeenCalled());

      expect(postedBody(post).edition?.isbn).toBeNull();
    });

    const where = (page: ReturnType<typeof mountPage>) => page.vm.$route.fullPath;

    it('opens the new book after a save with Add another unticked', async () => {
      const page = await mountWithDraft(fakeClient(savedPost()));

      await save(page, () => expect(where(page)).toBe('/books/42'));

      await settle(draftGone(key));
    });

    it('stays on the page after a save with Add another ticked', async () => {
      const page = await mountWithDraft(fakeClient(savedPost()));
      await page.get('[data-test="add-another"] input').setValue(true);

      await save(page, () => expect(page.find('[data-test="view-saved"]').exists()).toBe(true));

      expect(where(page)).toBe('/');
    });

    it('stays and shows the wishlist message with Add another unticked', async () => {
      const post = vi.fn().mockResolvedValue(answer(201, { bookId: 42, wishlistMessage: 'Removed from the wishlist.' }));
      const page = await mountWithDraft(fakeClient(post));

      await save(page, () => expect(noticeText(page)).toContain('Removed from the wishlist.'));

      expect(where(page)).toBe('/');
    });

    it('stays and shows the warning when the cover photo did not upload', async () => {
      await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
      const post = vi.fn().mockResolvedValueOnce(answer(201, { bookId: 42, wishlistMessage: null })).mockResolvedValueOnce(answer(500, {}));
      const page = await mountWithDraft(fakeClient(post));

      await save(page, () => expect(noticeText(page)).toContain('cover photo was not uploaded'));

      expect(where(page)).toBe('/');
    });

    describe('adding a copy to the book already in the library', () => {
      async function conflictedPage(copyDraft: Partial<AddBookForm> = {}) {
        const post = vi
          .fn()
          .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: 'Taken.' }))
          .mockResolvedValueOnce(answer(201, { copyId: 3 }));
        const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null, subjectGenres: [] }));
        const page = await mountWithDraft(fakeClient(post, get), copyDraft);
        await save(page, () => expect(page.find('[data-test="existing"]').exists()).toBe(true));
        return page;
      }

      it('opens the existing book when Add another is unticked', async () => {
        const page = await conflictedPage();

        await page.get('[data-test="add-copy"]').trigger('click');

        await settle(() => expect(where(page)).toBe('/books/7'));
      });

      it('stays when Add another is ticked', async () => {
        const page = await conflictedPage();
        await page.get('[data-test="add-another"] input').setValue(true);

        await page.get('[data-test="add-copy"]').trigger('click');
        await settle(() => expect(noticeText(page)).toContain('Added another copy of Dune.'));

        expect(where(page)).toBe('/');
      });
    });

    it('ignores a malformed ISBN left in the form under the no-ISBN switch', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post), { isbn: 'nope', noIsbn: true });

      await save(page, () => expect(post).toHaveBeenCalled());

      expect(postedBody(post).edition?.isbn).toBeNull();
    });

    it('clears the form and stays on the page after a save with Add another ticked', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post));
      await page.get('[data-test="add-another"] input').setValue(true);

      await save(page, () => expect(noticeText(page)).toContain('Ready for the next book'));

      expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
      expect((page.get('[data-test="add-another"] input').element as HTMLInputElement).checked).toBe(true);
      await settle(draftGone(key));
    });

    it('adds and removes other contributors and sends them in the work', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post));

      await page.get('[data-test="contributor-name"] input').setValue('Ann Editor');
      await page.get('[data-test="add-contributor"]').trigger('click');
      await page.get('[data-test="contributor-name"] input').setValue('Tom Drawer');
      await page.get('[data-test="add-contributor"]').trigger('click');
      expect(page.findAll('[data-test="contributor"]')).toHaveLength(2);
      expect((page.get('[data-test="contributor-name"] input').element as HTMLInputElement).value).toBe('');

      await page.findAll('[data-test="contributor"] .v-chip__close')[1]!.trigger('click');
      await save(page, () => expect(post).toHaveBeenCalled());

      expect(postedBody(post).work?.contributors).toEqual([{ name: 'Ann Editor', role: 'Editor' }]);
    });

    it('sends the work title and both cover URLs, blank as null', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post), {
        workTitle: 'Dune (work)',
        coverUrl: 'https://c.test/default.jpg',
        editionCoverUrl: 'https://c.test/edition.jpg',
      });

      await save(page, () => expect(post).toHaveBeenCalled());

      expect(postedBody(post)).toMatchObject({
        defaultCoverArtUrl: 'https://c.test/default.jpg',
        work: { title: 'Dune (work)' },
        edition: { coverUrl: 'https://c.test/edition.jpg' },
      });
    });

    it('sends no work title and no cover URLs when they are blank', async () => {
      const post = savedPost();
      const page = await mountWithDraft(fakeClient(post));

      await save(page, () => expect(post).toHaveBeenCalled());

      expect(postedBody(post)).toMatchObject({ defaultCoverArtUrl: null, work: { title: null }, edition: { coverUrl: null } });
    });

    it('shows the server errors for the cover URLs and the work title on their own fields', async () => {
      const errors = {
        defaultCoverArtUrl: ['Default cover is not acceptable.'],
        'edition.coverUrl': ['Edition cover is not acceptable.'],
        'work.title': ['Work title is too long.'],
      };
      const post = vi.fn().mockResolvedValue(answer(400, { errors }));
      const page = await mountWithDraft(fakeClient(post));

      await save(page, () => expect(page.text()).toContain('Default cover is not acceptable.'));

      expect(page.get('[data-test="default-cover-url"]').text()).toContain('Default cover is not acceptable.');
      expect(page.get('[data-test="edition-cover-url"]').text()).toContain('Edition cover is not acceptable.');
      expect(page.get('[data-test="workTitle"]').text()).toContain('Work title is too long.');
    });

    it('takes the pending-ISBN alert away when the draft banner is discarded', async () => {
      await saveDraft(key, { ...emptyForm(), title: 'Emma', authors: ['Jane Austen'] });
      const page = await mountAt(fakeClient(vi.fn(), vi.fn()), '?isbn=9780441172719');
      await settle(() => expect(page.find('[data-test="pending-isbn"]').exists()).toBe(true));

      await page.get('[data-test="discard-draft"]').trigger('click');

      await settle(() => expect(page.find('[data-test="pending-isbn"]').exists()).toBe(false));
    });

    it('holds the address ISBN back while the draft holds only photos', async () => {
      await saveDraft(photosKey, { lookup: [await storedCover()], cover: null });
      const get = vi.fn();
      const page = await mountAt(fakeClient(vi.fn(), get), '?isbn=9780441172719');

      await settle(() => expect(page.find('[data-test="pending-isbn"]').exists()).toBe(true));

      expect(get).not.toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', expect.anything());
    });
  });

  describe('a placeholder volume', () => {
    const inSeries = { seriesId: 4, seriesName: 'Dune Chronicles', seriesOrder: '12' };
    const volume = { bookId: 31, title: 'Dune Chronicles, Volume 12', order: 12 };
    const prompt = (page: ReturnType<typeof mountPage>) => page.find('[data-test="placeholder-prompt"]');

    it('is offered when the server reports one for the chosen series and order', async () => {
      const get = vi.fn().mockResolvedValue(answer(200, volume));
      const page = await mountWithDraft(fakeClient(vi.fn(), get), inSeries);

      await settle(() => expect(prompt(page).exists()).toBe(true));

      expect(get).toHaveBeenCalledWith('/api/series/{seriesId}/placeholder', {
        params: { path: { seriesId: 4 }, query: { order: 12 } },
      });
      expect(prompt(page).text()).toContain('You already have volume 12 as a placeholder: fill it in');
    });

    it('is not offered when the server reports none', async () => {
      const get = vi.fn().mockResolvedValue(answer(204, undefined));
      const page = await mountWithDraft(fakeClient(vi.fn(), get), inSeries);

      await settle(() => expect(get).toHaveBeenCalledWith('/api/series/{seriesId}/placeholder', expect.anything()));

      expect(prompt(page).exists()).toBe(false);
    });

    it('ignores an answer for an earlier order', async () => {
      let answerFirst: (value: Answer) => void = () => undefined;
      const get = vi
        .fn()
        .mockReturnValueOnce(new Promise<Answer>((resolve) => (answerFirst = resolve)))
        .mockResolvedValue(answer(204, undefined));
      const page = await mountWithDraft(fakeClient(vi.fn(), get), inSeries);
      await settle(() => expect(get).toHaveBeenCalledTimes(1));

      await page.get('[data-test="series-order"] input').setValue('13');
      await settle(() => expect(get).toHaveBeenCalledTimes(2));
      answerFirst(answer(200, volume));
      await flushPromises();

      expect(prompt(page).exists()).toBe(false);
    });

    it('is saved by filling the book in, not by adding a new one', async () => {
      const get = vi.fn().mockResolvedValue(answer(200, volume));
      const post = vi.fn().mockResolvedValue(answer(204, undefined));
      const router = emptyRouter();
      await saveDraft(key, { ...emptyForm(), title: 'Dune', authors: ['Frank Herbert'], isbn: '9780441172719', ...inSeries });
      const page = mountPage(fakeClient(post, get), router);
      await settle(() => expect(prompt(page).exists()).toBe(true));

      await page.get('[data-test="fill-placeholder"]').trigger('click');
      await save(page, () => expect(post).toHaveBeenCalled());

      expect(post).toHaveBeenCalledTimes(1);
      expect(post).toHaveBeenCalledWith('/api/books/{bookId}/fill-placeholder', {
        params: { path: { bookId: 31 } },
        body: expect.objectContaining({ title: 'Dune', authors: ['Frank Herbert'], isbn: '9780441172719' }),
      });
      await settle(async () => {
        expect(router.currentRoute.value.name).toBe('book-detail');
        await draftGone(key)();
      });
      expect(router.currentRoute.value.params.id).toBe('31');
    });

    it('is not filled in once dismissed', async () => {
      const get = vi.fn().mockResolvedValue(answer(200, volume));
      const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: null }));
      const page = await mountWithDraft(fakeClient(post, get), inSeries);
      await settle(() => expect(prompt(page).exists()).toBe(true));

      await page.get('[data-test="dismiss-placeholder"]').trigger('click');
      await save(page, () => expect(post).toHaveBeenCalled());

      expect(post.mock.calls[0]![0]).toBe('/api/books');
    });
  });
});
