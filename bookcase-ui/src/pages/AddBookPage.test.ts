import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import AddBookPage from './AddBookPage.vue';
import GenrePicker from './GenrePicker.vue';
import SeriesPicker from './SeriesPicker.vue';
import { emptyForm, type AddBookForm } from './addBookRules';
import { draftDatabaseName, loadDraft, saveDraft } from '../drafts/draftStore';
import { createBookcaseVuetify } from '../theme/vuetify';

const key = 'add-book';
const photosKey = 'add-book-photos';

// jsdom's Blob cannot be stored by fake-indexeddb; the Blob Response hands back is Node's own.
function storedCover(): Promise<Blob> {
  return new Response('c').blob();
}

// IndexedDB answers on later timers than a microtask flush waits for.
async function settle() {
  await new Promise((resolve) => setTimeout(resolve, 120));
  await flushPromises();
}

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

interface PickerLists {
  series: unknown[];
  genres: unknown[];
}

// The picker lists load on mount through the same GET; `lists` answers them and
// `get` the lookups. A null `lists` is no signal at all.
function fakeClient(post: ReturnType<typeof vi.fn>, get = vi.fn(), lists: PickerLists | null = { series: [], genres: [] }) {
  const GET = (path: string, init?: unknown) => {
    if (path !== '/api/series/options' && path !== '/api/genres/options') return get(path, init) as unknown;
    if (!lists) return Promise.reject(new TypeError('offline'));
    return Promise.resolve(answer(200, path === '/api/series/options' ? lists.series : lists.genres));
  };
  return { POST: post, GET } as never;
}

function mountPage(client: never) {
  return mount(AddBookPage, { props: { client }, global: { plugins: [createBookcaseVuetify()] } });
}

async function mountWithDraft(client: never, changes: Partial<AddBookForm> = {}) {
  await saveDraft(key, { ...emptyForm(), title: 'Dune', author: 'Frank Herbert', isbn: '9780441172719', ...changes });
  const page = mountPage(client);
  await settle();
  return page;
}

async function save(page: ReturnType<typeof mountPage>) {
  await page.get('form').trigger('submit');
  await settle();
}

const existingMatch = {
  bookId: 7,
  editionId: 12,
  title: 'Dune',
  authors: 'Frank Herbert',
  copyCount: 1,
  format: 'TradePaperback',
};

afterEach(async () => {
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
    mountPage(fakeClient(vi.fn()));
    await settle();

    expect((await loadDraft(key))?.savedAt).toBe(before);
  });

  it('discards the draft and resets the form', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()));

    await page.get('[data-test="discard-draft"]').trigger('click');
    await settle();

    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('saves a draft on every change', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await settle();

    await page.get('[data-test="title"] input').setValue('Emma');
    await settle();

    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma');
  });

  it('sends the mapped request, then clears the draft and shows the wishlist message', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: 'Removed from the wishlist.' }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(post).toHaveBeenCalledWith('/api/books', {
      body: expect.objectContaining({ title: 'Dune', work: expect.objectContaining({ synopsisSource: 'None' }) }),
    });
    expect(page.get('[data-test="notice"]').text()).toContain('Removed from the wishlist.');
    expect(await loadDraft(key)).toBeUndefined();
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
    await settle();
    await page.get('[data-test="series-order"] input').setValue('2');
    page.findComponent(GenrePicker).findComponent({ name: 'VAutocomplete' }).vm.$emit('update:modelValue', [2]);
    await settle();

    expect((await loadDraft<AddBookForm>(key))?.value).toMatchObject({ seriesId: 4, seriesOrder: '2', genreIds: [2] });
    await save(page);

    expect(post.mock.calls[0]![1]).toMatchObject({
      body: { series: { seriesId: 4, name: null, orderLabel: '2' }, work: { genreIds: [2] } },
    });
  });

  it('still saves when the series and genre lists cannot be loaded', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: null }));
    const page = await mountWithDraft(fakeClient(post, vi.fn(), null));

    expect(page.text()).toContain('The series list could not be loaded');
    expect(page.text()).toContain('The genre list could not be loaded');
    await save(page);

    expect(post.mock.calls[0]![1]).toMatchObject({ body: { series: null, work: { genreIds: null } } });
  });

  it('uploads the kept cover photo after a successful save, then clears the photos', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(201, { bookId: 7, wishlistMessage: null }))
      .mockResolvedValueOnce(answer(200, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(post.mock.calls.map(([path]) => path)).toEqual(['/api/books', '/api/books/{bookId}/cover']);
    expect(post.mock.calls[1]![1]).toMatchObject({ params: { path: { bookId: 7 } } });
    expect(page.get('[data-test="notice"]').text()).toBe('Saved.');
    expect(await loadDraft(photosKey)).toBeUndefined();
  });

  it('says the book was saved when the cover upload fails', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(201, { bookId: 7, wishlistMessage: null }))
      .mockResolvedValueOnce(answer(502, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(page.get('[data-test="notice"]').text()).toContain('The book was saved, but its cover photo was not uploaded');
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('does not upload the cover when the save fails', async () => {
    await saveDraft(photosKey, { lookup: [], cover: await storedCover() });
    const post = vi.fn().mockResolvedValue(answer(500, {}));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(post).toHaveBeenCalledTimes(1);
    expect((await loadDraft<{ cover: Blob }>(photosKey))?.value.cover).toHaveProperty('size', 1);
  });

  it('asks for the photos again when they cannot be restored', async () => {
    await saveDraft(photosKey, { lookup: [{ not: 'a blob' }], cover: null });
    const page = mountPage(fakeClient(vi.fn()));
    await settle();

    expect(page.get('[data-test="notice"]').text()).toBe('Your chosen photos could not be restored. Please choose them again.');
  });

  it('does not call the server while the form breaks a rule', async () => {
    const post = vi.fn();
    const page = await mountWithDraft(fakeClient(post), { author: '' });

    await save(page);

    expect(post).not.toHaveBeenCalled();
    expect(page.get('[data-test="author"]').text()).toContain('Enter an author.');
  });

  it('says there is no signal and keeps the draft when the request fails', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(page.get('[data-test="notice"]').text()).toContain('no signal');
    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Dune');
  });

  it('shows a 400 problem against its fields and keeps the draft', async () => {
    const post = vi
      .fn()
      .mockResolvedValue(answer(400, { errors: { 'edition.datePrinted': ['Could not read that date.'], body: ['Odd.'] } }));
    const page = await mountWithDraft(fakeClient(post), { datePrinted: 'someday' });

    await save(page);

    expect(page.get('[data-test="datePrinted"]').text()).toContain('Could not read that date.');
    expect(page.get('[data-test="general-error"]').text()).toBe('Odd.');
    expect(await loadDraft(key)).toBeDefined();
  });

  it('makes one request when the form is submitted twice while the first is pending', async () => {
    let finish: (value: Answer) => void = () => undefined;
    const post = vi.fn().mockReturnValue(new Promise<Answer>((resolve) => (finish = resolve)));
    const page = await mountWithDraft(fakeClient(post));

    await page.get('form').trigger('submit');
    await page.get('form').trigger('submit');
    finish(answer(201, { bookId: 7 }));
    await settle();

    expect(post).toHaveBeenCalledTimes(1);
  });

  it('keeps what was typed before the stored draft finished loading', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const page = mountPage(fakeClient(vi.fn()));
    await page.get('[data-test="title"] input').setValue('Emma');
    await settle();

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Emma');
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma');
  });

  it('shows the existing book on a 409 and adds another copy to it', async () => {
    const taken = '“Dune” with ISBN 9780441172719 is already in the library.';
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: taken }))
      .mockResolvedValueOnce(answer(201, { copyId: 3 }));
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null }));
    const page = await mountWithDraft(fakeClient(post, get), { copyCondition: 'Fine' });

    await save(page);

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
    expect(page.get('[data-test="notice"]').text()).toContain(taken);
    expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');

    await page.get('[data-test="add-copy"]').trigger('click');
    await settle();

    expect(post).toHaveBeenLastCalledWith('/api/editions/{editionId}/copies', {
      params: { path: { editionId: 12 } },
      body: { condition: 'Fine', dateAcquired: null, notes: null, label: null },
    });
    expect(page.get('[data-test="notice"]').text()).toBe('Added another copy of Dune.');
    expect(page.find('[data-test="existing"]').exists()).toBe(false);
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('keeps the draft when adding the copy fails', async () => {
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: 'Already in the library.' }))
      .mockRejectedValueOnce(new TypeError('Failed to fetch'));
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null }));
    const page = await mountWithDraft(fakeClient(post, get));
    await save(page);

    await page.get('[data-test="add-copy"]').trigger('click');
    await settle();

    expect(page.get('[data-test="notice"]').text()).toContain('no signal');
    expect(await loadDraft(key)).toBeDefined();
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

  async function lookUp(get: Parameters<typeof fakeClient>[1], changes: Partial<AddBookForm> = {}) {
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: '', author: '', ...changes });
    await page.get('[data-test="look-up"]').trigger('click');
    await settle();
    return page;
  }

  it('fills the blanks from the match and shows the series message', async () => {
    const get = vi
      .fn()
      .mockResolvedValue(answer(200, { existing: null, match: found, seriesSuggestion: { message: 'Looks like part of Dune.' } }));
    const page = await lookUp(get, { publisher: 'Mine' });

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect((page.get('[data-test="publisher"] input').element as HTMLInputElement).value).toBe('Mine');
    expect((page.get('[data-test="datePrinted"] input').element as HTMLInputElement).value).toBe('1973');
    expect(page.get('[data-test="series-suggestion"]').text()).toBe('Looks like part of Dune.');
  });

  it('shows the existing book with its add another copy action', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null }));
    const page = await lookUp(get);

    expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');
  });

  it('says so when no book has that ISBN', async () => {
    const page = await lookUp(vi.fn().mockResolvedValue(answer(404, { title: 'Not found' })));

    expect(page.get('[data-test="notice"]').text()).toContain('No book found for that ISBN');
  });

  it('puts a 400 on the ISBN field', async () => {
    const problem = { errors: { isbn: ['An ISBN has 10 or 13 characters.'] } };
    const page = await lookUp(vi.fn().mockResolvedValue(answer(400, problem)));

    expect(page.get('[data-test="isbn"]').text()).toContain('An ISBN has 10 or 13 characters.');
  });

  it('keeps the draft and says there is no signal when the lookup cannot run', async () => {
    const page = await lookUp(vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));

    expect(page.get('[data-test="notice"]').text()).toContain('no signal');
    expect(await loadDraft(key)).toBeDefined();
  });

  it('lists search candidates and fills the form from the one picked', async () => {
    const get = vi
      .fn()
      .mockResolvedValueOnce(answer(200, [work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockResolvedValueOnce(answer(200, { message: 'Part of the Dune series.' }));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune mess', author: 'herbert', isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle();
    expect(get).toHaveBeenCalledWith('/api/lookups/search', { params: { query: { title: 'dune mess', author: 'herbert' } } });
    const rows = page.findAll('[data-test="candidate"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.text()).toContain('Frank Herbert, 1965');

    await rows[1]!.trigger('click');
    await settle();

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune Messiah');
    expect((page.get('[data-test="author"] input').element as HTMLInputElement).value).toBe('Frank Herbert');
    expect(page.find('[data-test="candidates"]').exists()).toBe(false);
    expect(get).toHaveBeenLastCalledWith('/api/lookups/series-suggestion', {
      params: { query: { title: 'Dune Messiah', author: 'Frank Herbert' } },
    });
    expect(page.get('[data-test="series-suggestion"]').text()).toBe('Part of the Dune series.');
  });

  it('drops a series answer that arrives after a later pick', async () => {
    let answerFirst: (value: unknown) => void = () => undefined;
    const get = vi
      .fn()
      .mockResolvedValueOnce(answer(200, [work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockReturnValueOnce(new Promise((resolve) => (answerFirst = resolve)))
      .mockResolvedValueOnce(answer(200, [work, { ...work, workKey: '/works/2', title: 'Dune Messiah' }]))
      .mockResolvedValueOnce(answer(200, { message: 'Messiah is book 2 of Dune.' }));
    const page = await mountWithDraft(fakeClient(vi.fn(), get), { title: 'dune', author: '', isbn: '' });

    await page.get('[data-test="search"]').trigger('click');
    await settle();
    await page.findAll('[data-test="candidate"]')[0]!.trigger('click');
    await page.get('[data-test="search"]').trigger('click');
    await settle();
    await page.findAll('[data-test="candidate"]')[1]!.trigger('click');
    await settle();
    answerFirst(answer(200, { message: 'Dune is book 1 of Dune.' }));
    await settle();

    expect(page.get('[data-test="series-suggestion"]').text()).toBe('Messiah is book 2 of Dune.');
  });
});
