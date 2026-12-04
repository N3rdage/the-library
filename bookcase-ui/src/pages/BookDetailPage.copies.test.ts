import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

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
  notes: null,
  coverUrl: null,
  dateAdded: '2026-01-02T00:00:00Z',
  works: [{ id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '1987', genres: [], synopsis: null }],
  editions: [{
    id: 5,
    formatDisplay: 'Hardcover',
    isbn: '9780552131063',
    editionNumber: null,
    publisher: 'Corgi',
    datePrintedDisplay: 'Oct 1987',
    coverUrl: null,
    isUserSupplied: false,
    copies: [{ id: 4, condition: 'Fine', label: null, notes: null, dateAcquired: null, disposition: 'Owned', openLoan: null }],
  }],
  tags: [],
  series: null,
  synopsis: null,
};
const copyForm = { id: 4, condition: 'Fine', dateAcquired: null, notes: null, label: null };

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function mountPage() {
  const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, book)
      : path === '/api/copies/{copyId}/edit-form' ? answer(200, copyForm)
        : answer(200, [])));
  const put = vi.fn().mockResolvedValue(answer(204, undefined));
  const post = vi.fn().mockResolvedValue(answer(201, { copyId: 11 }));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: put, POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, put, post };
}

const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

describe('BookDetailPage copies', () => {
  it('adds a copy to the edition and refreshes in place', async () => {
    const { page, get, post } = mountPage();
    await flushPromises();

    await page.get('[data-test="add-copy"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="copy-dialog"]').text()).toContain('Add copy');

    const before = bookLoads(get);
    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/editions/{editionId}/copies', expect.objectContaining({ params: { path: { editionId: 5 } } }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="loading"]').exists()).toBe(false);
  });

  it('edits a copy and refreshes in place', async () => {
    const { page, get, put } = mountPage();
    await flushPromises();

    await page.get('[data-test="edit-copy"]').trigger('click');
    await flushPromises();
    expect(get).toHaveBeenCalledWith('/api/copies/{copyId}/edit-form', { params: { path: { copyId: 4 } } });

    const before = bookLoads(get);
    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/copies/{copyId}', expect.objectContaining({ params: { path: { copyId: 4 } } }));
    expect(bookLoads(get)).toBe(before + 1);
  });
});
