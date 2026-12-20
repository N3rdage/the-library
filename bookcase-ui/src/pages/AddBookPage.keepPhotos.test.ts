import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createMemoryHistory, createRouter } from 'vue-router';
import AddBookPage from './AddBookPage.vue';
import { emptyForm } from './addBookRules';
import { draftDatabaseName, loadDraft, saveDraft } from '../drafts/draftStore';
import { createBookcaseVuetify } from '../theme/vuetify';
import type { VSelect } from 'vuetify/components';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));

const key = 'add-book';
const photosKey = 'add-book-photos';

// jsdom's Blob cannot be stored by fake-indexeddb; the Blob Response hands back is Node's own.
const storedPhoto = (text: string) => new Response(text).blob();

async function settle(until: () => unknown) {
  await vi.waitFor(until);
  await flushPromises();
}

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const savedBook = answer(201, { bookId: 7, wishlistMessage: null });
const bookDetail = answer(200, { id: 7, editions: [{ id: 31 }] });

const noReading = { authors: [], contributors: [], isReferenceWork: false, genreHint: null };
const lookup = {
  existing: null,
  isbnMatch: null,
  candidates: [],
  hints: { title: 'Dune', author: 'Frank Herbert', publisher: null, year: null, editionNumber: null },
  asksYear: false,
  asksFormat: false,
  reading: noReading,
  isbnMatchGenreIds: [],
  referenceGenreIds: [],
  answeredCatalogues: [],
  failedCatalogues: [],
};

// `images` answers each image upload in turn; the rest of the traffic is fixed.
function setup(images: Answer[] = []) {
  const uploads = [...images];
  const post = vi.fn((path: string) => {
    if (path === '/api/books') return Promise.resolve(savedBook);
    if (path === '/api/lookups/photo') return Promise.resolve(answer(200, lookup));
    if (path === '/api/editions/{editionId}/images') return Promise.resolve(uploads.shift() ?? answer(201, {}));
    return Promise.resolve(answer(200, {}));
  });
  const get = vi.fn((path: string) => {
    if (path === '/api/books/{bookId}') return Promise.resolve(bookDetail);
    if (path === '/api/ai/providers') return Promise.resolve(answer(200, { providers: [], defaultProvider: null }));
    return Promise.resolve(answer(200, []));
  });
  return { post, get, client: { POST: post, GET: get } as never };
}

const imageCalls = (post: ReturnType<typeof setup>['post']) =>
  post.mock.calls.filter(([path]) => path === '/api/editions/{editionId}/images') as unknown as [string, { params: unknown; body: { kind: string } }][];

async function mountWithPhotos(client: never, photos: { lookup: Blob[]; kept?: { photo: Blob; kind: string }[] }) {
  await saveDraft(key, { ...emptyForm(), title: 'Dune', authors: ['Frank Herbert'], isbn: '9780441172719' });
  await saveDraft(photosKey, { cover: null, kept: [], ...photos });
  const router = createRouter({ history: createMemoryHistory(), routes: [{ name: 'book-detail', path: '/books/:id', component: { template: '<div />' } }] });
  const page = mount(AddBookPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await settle(() => expect(page.find('[data-test="draft-restored"]').exists()).toBe(true));
  await settle(() => expect(page.find('[data-test="keep-photos"]').exists()).toBe(true));
  return page;
}

const save = async (page: Awaited<ReturnType<typeof mountWithPhotos>>, until: () => unknown) => {
  await page.get('form').trigger('submit');
  await settle(until);
};

const noticeText = (page: Awaited<ReturnType<typeof mountWithPhotos>>) => page.get('[data-test="notice"]').text();

beforeEach(() => {
  let made = 0;
  URL.createObjectURL = () => `blob:keep-page-${++made}`;
  URL.revokeObjectURL = vi.fn();
});

enableAutoUnmount(afterEach);

afterEach(async () => {
  await deleteDB(draftDatabaseName);
});

describe('AddBookPage keeping lookup photos', () => {
  it('stores nothing when no photo is ticked', async () => {
    const { client, post, get } = setup();
    const page = await mountWithPhotos(client, { lookup: [await storedPhoto('a')] });

    await save(page, () => expect(noticeText(page)).toMatch(/^Saved\./));

    expect(imageCalls(post)).toEqual([]);
    expect(get.mock.calls.some(([path]) => path === '/api/books/{bookId}')).toBe(false);
  });

  it('uploads a ticked photo with the chosen kind to the saved edition', async () => {
    const { client, post } = setup();
    const page = await mountWithPhotos(client, { lookup: [await storedPhoto('a'), await storedPhoto('b')] });

    await page.findAll('[data-test="keep-photo-tick"] input')[1]!.setValue(true);
    page.getComponent<typeof VSelect>('[data-test="keep-photo-kind"]').vm.$emit('update:modelValue', 'Back');
    await save(page, () => expect(imageCalls(post)).toHaveLength(1));

    const [, init] = imageCalls(post)[0]!;
    expect(init).toMatchObject({ params: { path: { editionId: 31 } }, body: { kind: 'Back' } });
    await settle(async () => expect(await loadDraft(photosKey)).toBeUndefined());
  });

  it('warns when an upload fails, keeps the book saved and still uploads the others', async () => {
    const { client, post } = setup([answer(502, {})]);
    const page = await mountWithPhotos(client, {
      lookup: [],
      kept: [
        { photo: await storedPhoto('a'), kind: 'Front' },
        { photo: await storedPhoto('b'), kind: 'Spine' },
      ],
    });

    await save(page, () => expect(imageCalls(post)).toHaveLength(2));

    expect(noticeText(page)).toContain('The book was saved, but 1 of 2 photos were not kept.');
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('keeps a ticked photo through the photo match, which clears the lookup list', async () => {
    const { client, post } = setup();
    const page = await mountWithPhotos(client, { lookup: [await storedPhoto('a')] });

    await page.get('[data-test="keep-photo-tick"] input').setValue(true);
    await page.get('[data-test="read-photos"]').trigger('click');
    await settle(() => expect(page.find('[data-test="none-of-these"]').exists()).toBe(true));
    await page.get('[data-test="none-of-these"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="photo-count"]').exists()).toBe(false);
    expect(page.find('[data-test="keep-photo-tick"]').exists()).toBe(true);

    await save(page, () => expect(imageCalls(post)).toHaveLength(1));
    expect(imageCalls(post)[0]![1].body.kind).toBe('Front');
  });

  it('says the ticked photos were not kept when the save fills a placeholder', async () => {
    const { client, post, get } = setup();
    const placeholder = { bookId: 31, title: 'Dune Chronicles, Volume 12', order: 12 };
    get.mockImplementation((path: string) =>
      Promise.resolve(path === '/api/series/{seriesId}/placeholder' ? answer(200, placeholder) : answer(200, [])),
    );
    await saveDraft(key, {
      ...emptyForm(),
      title: 'Dune',
      authors: ['Frank Herbert'],
      isbn: '9780441172719',
      seriesId: 4,
      seriesOrder: '12',
    });
    await saveDraft(photosKey, { cover: null, kept: [], lookup: [await storedPhoto('a')] });
    const router = createRouter({ history: createMemoryHistory(), routes: [{ name: 'book-detail', path: '/books/:id', component: { template: '<div />' } }] });
    const page = mount(AddBookPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
    await settle(() => expect(page.find('[data-test="keep-photos"]').exists()).toBe(true));
    await page.get('[data-test="keep-photo-tick"] input').setValue(true);
    await settle(() => expect(page.find('[data-test="fill-placeholder"]').exists()).toBe(true));

    await page.get('[data-test="fill-placeholder"]').trigger('click');
    await save(page, () => expect(post).toHaveBeenCalledWith('/api/books/{bookId}/fill-placeholder', expect.anything()));
    await settle(() => expect(noticeText(page)).toContain('The photos ticked to keep were not kept'));

    expect(imageCalls(post)).toEqual([]);
    expect(router.currentRoute.value.name).toBeUndefined();
  });

  it('restores a draft saved before photos could be kept', async () => {
    const { client } = setup();
    await saveDraft(key, { ...emptyForm(), title: 'Dune', authors: ['Frank Herbert'] });
    await saveDraft(photosKey, { lookup: [await storedPhoto('a')], cover: null });
    const router = createRouter({ history: createMemoryHistory(), routes: [] });
    const page = mount(AddBookPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });

    await settle(() => expect(page.findAll('[data-test="keep-photo"]')).toHaveLength(1));
    expect((page.get('[data-test="keep-photo-tick"] input').element as HTMLInputElement).checked).toBe(false);
  });
});
