import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const copy = { id: 31, condition: 'Good', label: 'signed', notes: null, dateAcquired: null, disposition: 'Owned', openLoan: null };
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
    copies: [copy],
    images: [
      { id: 2, kind: 'Back', caption: null, copyId: null, url: 'https://img.example/2.jpg', sortOrder: 2 },
      { id: 1, kind: 'Front', caption: null, copyId: null, url: 'https://img.example/1.jpg', sortOrder: 1 },
    ],
  }],
  tags: [],
  series: null,
  synopsis: null,
};

const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

describe('BookDetailPage edition images', () => {
  it('shows the strip for an edition with images, in order, and reloads after a change', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, book));
    const del = vi.fn().mockResolvedValue(answer(204, undefined));
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, DELETE: del } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="image-count"]').text()).toBe('Images: 2 of 12');
    expect(page.findAll('[data-test="image-thumb"] img').map((img) => img.attributes('src'))).toEqual([
      'https://img.example/1.jpg',
      'https://img.example/2.jpg',
    ]);

    const before = bookLoads(get);
    await page.get('[data-test="manage-images"]').trigger('click');
    await page.get('[data-test="image-remove"]').trigger('click');
    await page.get('[data-test="remove-image-confirm"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/editions/{editionId}/images/{imageId}', { params: { path: { editionId: 5, imageId: 1 } } });
    expect(bookLoads(get)).toBe(before + 1);
  });

  it('offers an edition with no images the Add image button', async () => {
    const bare = { ...book, editions: [{ ...book.editions[0]!, images: undefined }] };
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: vi.fn().mockResolvedValue(answer(200, bare)) } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="image-count"]').text()).toBe('Images: 0 of 12');
    expect(page.get('[data-test="add-image"]').attributes('disabled')).toBeUndefined();
  });
});
