import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));

vi.mock('../photos/cropJpeg', () => ({ cropToJpeg: vi.fn(() => Promise.resolve(new Blob(['cropped photo']))) }));

enableAutoUnmount(afterEach);

beforeEach(() => {
  URL.createObjectURL = () => 'blob:cover';
  URL.revokeObjectURL = () => undefined;
});

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const book = {
  id: 9,
  title: 'Mort',
  category: 'Fiction',
  status: 'Read',
  rating: 4,
  notes: 'Lent twice.',
  coverUrl: null,
  dateAdded: '2026-01-02T00:00:00Z',
  works: [{ id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '1987', genres: [], synopsis: null }],
  editions: [{ id: 5, formatDisplay: 'Hardcover', isbn: '9780552131063', editionNumber: null, publisher: 'Corgi', datePrintedDisplay: 'Oct 1987', coverUrl: null, isUserSupplied: false, copies: [] }],
  tags: [],
  series: null,
  synopsis: null,
};
const editionForm = { id: 5, bookId: 9, isbn: '9780552131063', format: 'Hardcover', publisher: 'Corgi', datePrinted: 'Oct 1987', coverUrl: null };

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function mountPage() {
  const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, book)
      : path === '/api/editions/{editionId}/edit-form' ? answer(200, editionForm)
        : answer(200, [])));
  const put = vi.fn().mockResolvedValue(answer(204, undefined));
  const post = vi.fn().mockResolvedValue(answer(201, { editionId: 77 }));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: put, POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, put, post };
}

const notesValue = (page: ReturnType<typeof mount>) => (page.get('[data-test="notes-input"] textarea').element as HTMLTextAreaElement).value;
const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

describe('BookDetailPage editions', () => {
  it('counts editions and copies in the card header, and folds each edition on its own', async () => {
    const copy = (id: number) => ({ id, condition: 'Good', label: null, notes: null, dateAcquired: null, disposition: 'Owned', openLoan: null });
    const twoEditions = {
      ...book,
      editions: [
        { ...book.editions[0]!, copies: [copy(1), copy(2)] },
        { ...book.editions[0]!, id: 6, isbn: null, copies: [copy(3)] },
      ],
    };
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: vi.fn().mockResolvedValue(answer(200, twoEditions)) } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="editions-summary"]').text()).toBe('2 editions · 3 copies');
    const toggles = page.findAll('[data-test="copies-toggle"]');
    expect(toggles.map((t) => t.text())).toEqual(['2 copies', '1 copy']);

    await toggles[1]!.trigger('click');
    expect(page.findAll('[data-test="edition-copies"]')).toHaveLength(1);
    expect(page.get('[data-test="edition-copies"] [data-test="copy"]').text()).toContain('Copy 1');
    expect(page.findAll('[data-test="copy"]')).toHaveLength(1);

    await toggles[1]!.trigger('click');
    expect(page.find('[data-test="edition-copies"]').exists()).toBe(false);
  });

  it('adds an edition and refreshes in place', async () => {
    const { page, get, post } = mountPage();
    await flushPromises();

    await page.get('[data-test="add-edition"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="edition-dialog"]').text()).toContain('Add edition');

    const before = bookLoads(get);
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/editions', expect.objectContaining({ params: { path: { bookId: 9 } } }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="loading"]').exists()).toBe(false);
  });

  it('edits an edition and refreshes in place', async () => {
    const { page, get, put } = mountPage();
    await flushPromises();

    await page.get('[data-test="edit-edition"]').trigger('click');
    await flushPromises();
    expect(get).toHaveBeenCalledWith('/api/editions/{editionId}/edit-form', { params: { path: { editionId: 5 } } });

    const before = bookLoads(get);
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/editions/{editionId}', expect.objectContaining({ params: { path: { editionId: 5 } } }));
    expect(bookLoads(get)).toBe(before + 1);
  });
});

describe('BookDetailPage edition cover photo', () => {
  it('offers Upload photo on an edition without a cover and Replace photo on one with', async () => {
    const { page, get } = mountPage();
    await flushPromises();
    expect(page.get('[data-test="edition-photo"]').text()).toBe('Upload photo');

    get.mockImplementation((path: string) => Promise.resolve(path === '/api/books/{bookId}'
      ? answer(200, { ...book, editions: [{ ...book.editions[0], coverUrl: 'https://covers.example/x.jpg' }] })
      : answer(200, [])));
    await page.get('[data-test="edit-edition"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edition-photo"]').text()).toBe('Replace photo');
  });

  it('opens the upload dialog for that edition and refreshes the book after an upload', async () => {
    const { page, get, post } = mountPage();
    await flushPromises();
    await page.get('[data-test="edition-photo"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="edition-cover-dialog"]').text()).toContain('Upload cover photo');

    const field = page.get('[data-test="cover-file"]');
    Object.defineProperty(field.element, 'files', { value: [new File(['jpeg'], 'cover.jpg')], configurable: true });
    await field.trigger('change');
    await flushPromises();
    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();
    post.mockResolvedValue(answer(200, { coverUrl: 'https://covers.example/x.jpg' }));
    const before = bookLoads(get);
    await page.get('[data-test="cover-upload"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/editions/{editionId}/cover', expect.objectContaining({ params: { path: { editionId: 5 } } }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="edition-cover-dialog"]').exists()).toBe(false);
  });

  it('tells the user when an edition was saved without its cover photo', async () => {
    const { page, post } = mountPage();
    await flushPromises();
    await page.get('[data-test="add-edition"]').trigger('click');
    await flushPromises();
    const field = page.get('[data-test="edition-photo-file"]');
    Object.defineProperty(field.element, 'files', { value: [new File(['jpeg'], 'cover.jpg')], configurable: true });
    await field.trigger('change');
    await flushPromises();
    await page.get('[data-test="crop-use"]').trigger('click');
    await flushPromises();
    post.mockResolvedValueOnce(answer(201, { editionId: 77 }))
      .mockResolvedValueOnce(answer(503, { detail: 'Cover storage is not configured.' }));

    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('The edition was saved, but its cover photo was not uploaded (Cover storage is not configured).');
  });
});

describe('BookDetailPage notes across reloads', () => {
  it('keeps unsaved notes when "Try again" follows a failed refresh', async () => {
    const { page, get } = mountPage();
    await flushPromises();
    await page.get('[data-test="notes-input"] textarea').setValue('Typed since');
    await page.get('[data-test="edit-edition"]').trigger('click');
    await flushPromises();

    get.mockImplementationOnce(() => Promise.resolve(answer(500, {})));
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();
    expect(page.find('[data-test="failed"]').exists()).toBe(true);

    get.mockImplementation((path: string) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, { ...book, notes: 'Changed elsewhere.' }) : answer(200, [])));
    await page.get('[data-test="retry"]').trigger('click');
    await flushPromises();

    expect(notesValue(page)).toBe('Typed since');
    expect(page.get('[data-test="notes-state"]').text()).toContain('unsaved');
  });

  it('does not bring back older server notes when a notes save finished during the reload', async () => {
    const { page, get, put } = mountPage();
    await flushPromises();
    await page.get('[data-test="edit-edition"]').trigger('click');
    await flushPromises();

    let finish: (v: unknown) => void = () => undefined;
    get.mockImplementationOnce(() => new Promise((resolve) => { finish = resolve; }));
    await page.get('[data-test="edition-save"]').trigger('click');
    await flushPromises();

    await page.get('[data-test="notes-input"] textarea').setValue('Typed during reload');
    await page.get('[data-test="notes-input"] textarea').trigger('blur');
    await flushPromises();
    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Typed during reload' } });

    finish(answer(200, book));
    await flushPromises();

    expect(notesValue(page)).toBe('Typed during reload');
    expect(page.get('[data-test="notes-state"]').text()).toMatch(/saved$/);
  });
});
