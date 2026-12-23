import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import AddWorkDialog from './AddWorkDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function book(extra: object = {}) {
  return {
    id: 9,
    title: 'Omnibus',
    category: 'Fiction',
    status: 'Read',
    rating: 4,
    notes: null,
    coverUrl: null,
    dateAdded: '2026-01-02T00:00:00Z',
    works: [{ id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '', genres: [], synopsis: null }],
    editions: [],
    tags: [],
    series: null,
    synopsis: null,
    ...extra,
  };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function mountPage(extra: object = {}) {
  const put = vi.fn().mockResolvedValue(answer(204));
  const get = vi.fn((path: string) => Promise.resolve(path === '/api/books/{bookId}' ? answer(200, book(extra)) : answer(200, [])));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: put, POST: vi.fn(), DELETE: vi.fn() } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, put };
}

const pressed = (page: ReturnType<typeof mount>) =>
  page.findAll('[data-test="book-collection-state"] [data-test="choice"]')
    .filter((b) => b.attributes('aria-pressed') === 'true').map((b) => b.attributes('data-choice'));

describe('BookDetailPage collection state', () => {
  it('treats a missing state as nothing said: no choice is marked', async () => {
    const { page } = mountPage();
    await flushPromises();

    expect(page.find('[data-test="book-collection-state"]').exists()).toBe(true);
    expect(pressed(page)).toEqual([]);
  });

  it('marks the current choice and lets another be chosen', async () => {
    const { page, put } = mountPage({ collectionState: 'NotVerified' });
    await flushPromises();
    expect(pressed(page)).toEqual(['NotVerified']);

    await page.get('[data-test="book-collection-state"] [data-choice="Verified"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: 9 } },
      body: { state: 'Verified' },
    });
  });

  it('offers to mark the book verified after works are added, and applies nothing by itself', async () => {
    const { page, put } = mountPage({ collectionState: 'Suspected' });
    await flushPromises();
    expect(page.find('[data-test="verify-offer"]').exists()).toBe(false);

    page.getComponent(AddWorkDialog).vm.$emit('saved');
    await flushPromises();

    expect(page.find('[data-test="verify-offer"]').exists()).toBe(true);
    expect(put).not.toHaveBeenCalled();

    await page.get('[data-test="verify-offer-accept"]').trigger('click');
    await flushPromises();
    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: 9 } },
      body: { state: 'Verified' },
    });
    expect(page.find('[data-test="verify-offer"]').exists()).toBe(false);
  });

  it('closes the offer when a choice is made with the control instead', async () => {
    const { page } = mountPage({ collectionState: 'NotVerified' });
    await flushPromises();
    page.getComponent(AddWorkDialog).vm.$emit('saved');
    await flushPromises();
    expect(page.find('[data-test="verify-offer"]').exists()).toBe(true);

    await page.get('[data-test="book-collection-state"] [data-choice="NotACollection"]').trigger('click');
    await flushPromises();

    expect(page.find('[data-test="verify-offer"]').exists()).toBe(false);
  });

  it('says so when marking verified cannot reach the server', async () => {
    const { page, put } = mountPage({ collectionState: 'Suspected' });
    await flushPromises();
    page.getComponent(AddWorkDialog).vm.$emit('saved');
    await flushPromises();
    put.mockRejectedValueOnce(new TypeError('offline'));

    await page.get('[data-test="verify-offer-accept"]').trigger('click');
    await flushPromises();

    expect(page.text()).toContain('Could not mark the book verified. Check your connection and try again.');
    expect(page.get('[data-test="verify-offer-accept"]').attributes('disabled')).toBeUndefined();
  });

  it('makes no offer for a book already verified', async () => {
    const { page } = mountPage({ collectionState: 'Verified' });
    await flushPromises();

    page.getComponent(AddWorkDialog).vm.$emit('saved');
    await flushPromises();

    expect(page.find('[data-test="verify-offer"]').exists()).toBe(false);
  });
});
