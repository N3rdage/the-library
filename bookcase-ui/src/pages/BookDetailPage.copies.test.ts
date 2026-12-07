import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';
import { mdiArchive, mdiKeyboardReturn, mdiPencil, mdiPlus, mdiRestore, mdiTrayArrowUp } from '../theme/icons';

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

const removedCopy = { id: 6, condition: 'Good', label: null, notes: null, dateAcquired: null, disposition: 'Lost', removedOn: '2026-03-09', removalNote: 'Left on a train', openLoan: null };
const lentCopy = { id: 7, condition: 'Good', label: null, notes: null, dateAcquired: null, disposition: 'Owned', openLoan: { loanId: 2, borrowerName: 'Sam', lentOn: '2026-03-01', dueOn: null } };

// Mounts the page, waits for the book, and opens every edition's folded copies.
async function mountPage(extraCopies: object[] = [], wishlist: unknown = answer(200, { outcome: 'Added' })) {
  const withCopies = { ...book, editions: [{ ...book.editions[0], copies: [...book.editions[0]!.copies, ...extraCopies] }] };
  const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, withCopies)
      : path === '/api/copies/{copyId}/edit-form' ? answer(200, copyForm)
        : answer(200, [])));
  const put = vi.fn().mockResolvedValue(answer(204, undefined));
  const del = vi.fn().mockResolvedValue(answer(204, undefined));
  const post = vi.fn((path: string) => Promise.resolve(
    path === '/api/books/{bookId}/copies/{copyId}/wishlist' ? wishlist
      : path === '/api/copies/{copyId}/removal' ? answer(204, undefined)
        : answer(201, { copyId: 11 })));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: put, POST: post, DELETE: del } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  for (const toggle of page.findAll('[data-test="copies-toggle"]')) await toggle.trigger('click');
  return { page, get, put, post, del };
}

async function removeWith(page: Awaited<ReturnType<typeof mountPage>>['page'], reason: string) {
  await page.get('[data-test="remove-copy"]').trigger('click');
  await flushPromises();
  (page.getComponent('[data-test="remove-reason"]') as VueWrapper).vm.$emit('update:modelValue', reason);
  await flushPromises();
  await page.get('[data-test="remove-confirm"]').trigger('click');
  await flushPromises();
}

const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

describe('BookDetailPage copies', () => {
  it('draws each copy action as a tappable row action with the icon Blazor uses', async () => {
    const { page } = await mountPage([removedCopy, lentCopy]);
    await flushPromises();

    const icons: Record<string, string> = {
      'edit-copy': mdiPencil,
      'lend-copy': mdiTrayArrowUp,
      'remove-copy': mdiArchive,
      'return-loan': mdiKeyboardReturn,
      'restore-copy': mdiRestore,
      'add-copy': mdiPlus,
    };
    for (const [test, icon] of Object.entries(icons)) {
      const button = page.get(`[data-test="${test}"]`);
      expect(button.classes(), test).toContain('row-action');
      expect(button.classes(), test).not.toContain('v-btn--size-x-small');
      expect(button.find('.v-btn__prepend path').attributes('d'), test).toBe(icon);
    }
  });

  it('adds a copy to the edition and refreshes in place', async () => {
    const { page, get, post } = await mountPage();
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
    const { page, get, put } = await mountPage();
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

describe('BookDetailPage removing and restoring copies', () => {
  it('removes a copy, refreshes, and offers no wishlist for a donation', async () => {
    const { page, get, post } = await mountPage();
    await flushPromises();

    const before = bookLoads(get);
    await removeWith(page, 'Donated');

    expect(post).toHaveBeenCalledWith('/api/copies/{copyId}/removal', expect.objectContaining({ params: { path: { copyId: 4 } } }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.get('[data-test="notice"]').text()).toBe('Copy removed');
    expect(page.find('[data-test="wishlist-dialog"]').exists()).toBe(false);
  });

  it('offers the wishlist after a loss and reports it added', async () => {
    const { page, post } = await mountPage();
    await flushPromises();
    await removeWith(page, 'Lost');

    expect(page.get('[data-test="wishlist-dialog"]').text()).toContain('"Mort" is gone from your collection. Add it to your wishlist?');
    await page.get('[data-test="wishlist-yes"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/copies/{copyId}/wishlist', { params: { path: { bookId: 9, copyId: 4 } } });
    expect(page.get('[data-test="notice"]').text()).toBe('Added to your wishlist');
    expect(page.find('[data-test="wishlist-dialog"]').exists()).toBe(false);
  });

  it('reports a book already on the wishlist after damage', async () => {
    const { page } = await mountPage([], answer(200, { outcome: 'AlreadyOnWishlist' }));
    await flushPromises();
    await removeWith(page, 'Damaged');
    await page.get('[data-test="wishlist-yes"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="notice"]').text()).toBe('Already on your wishlist');
  });

  it('declines the wishlist offer without a call', async () => {
    const { page, post } = await mountPage();
    await flushPromises();
    await removeWith(page, 'Lost');
    await page.get('[data-test="wishlist-no"]').trigger('click');
    await flushPromises();

    expect(post).not.toHaveBeenCalledWith('/api/books/{bookId}/copies/{copyId}/wishlist', expect.anything());
    expect(page.find('[data-test="wishlist-dialog"]').exists()).toBe(false);
  });

  it('cannot remove a copy that is lent out', async () => {
    const { page } = await mountPage([lentCopy]);
    await flushPromises();

    const buttons = page.findAll('[data-test="remove-copy"]');
    expect(buttons[0]!.attributes('disabled')).toBeUndefined();
    expect(buttons[1]!.attributes('disabled')).toBeDefined();
  });

  it('restores a removed copy and refreshes', async () => {
    const { page, get, del } = await mountPage([removedCopy]);
    await flushPromises();

    const before = bookLoads(get);
    await page.get('[data-test="restore-copy"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/copies/{copyId}/removal', { params: { path: { copyId: 6 } } });
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.get('[data-test="notice"]').text()).toBe('Copy restored');
  });

  it('shows the server reason when a copy cannot be restored', async () => {
    const { page, del } = await mountPage([removedCopy]);
    await flushPromises();
    del.mockResolvedValue(answer(409, { detail: 'That copy is already back in the collection.' }));

    await page.get('[data-test="restore-copy"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toBe('That copy is already back in the collection.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
  });

  it('says the copy is gone when a restore finds no copy', async () => {
    const { page, del } = await mountPage([removedCopy]);
    await flushPromises();
    del.mockResolvedValue(answer(404, { title: 'Not found', status: 404, detail: 'Copy 6 not found.' }));

    await page.get('[data-test="restore-copy"]').trigger('click');
    await flushPromises();

    const text = page.get('[data-test="edit-error"]').text();
    expect(text).toBe('That copy no longer exists; the page has been reloaded.');
    expect(text).not.toContain('Copy 6 not found');
  });

  it('edits a removed copy', async () => {
    const { page, get } = await mountPage([removedCopy]);
    await flushPromises();

    await page.get('[data-test="edit-removed-copy"]').trigger('click');
    await flushPromises();

    expect(get).toHaveBeenCalledWith('/api/copies/{copyId}/edit-form', { params: { path: { copyId: 6 } } });
  });
});
