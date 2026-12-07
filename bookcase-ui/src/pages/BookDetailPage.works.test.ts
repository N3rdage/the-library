import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const work = (id: number, title: string) =>
  ({ id, title, subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '', genres: [], synopsis: null });

function bookWith(works: object[]) {
  return {
    id: 9,
    title: 'Omnibus',
    category: 'Fiction',
    status: 'Read',
    rating: 4,
    notes: null,
    coverUrl: null,
    dateAdded: '2026-01-02T00:00:00Z',
    works,
    editions: [],
    tags: [],
    series: null,
    synopsis: null,
  };
}

const two = [work(3, 'Mort'), work(4, 'Sourcery')];

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function mountPage(works: object[], del = vi.fn().mockResolvedValue(answer(200, { title: 'Sourcery' }))) {
  const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, bookWith(works)) : answer(200, [])));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: vi.fn(), DELETE: del } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, del };
}

// A compendium's works start collapsed; open every row.
async function expandAll(page: ReturnType<typeof mount>) {
  for (const toggle of page.findAll('[data-test="work-toggle"]')) await toggle.trigger('click');
}

const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

describe('BookDetailPage works', () => {
  it('offers neither Remove nor Reorder for a book with one work', async () => {
    const { page } = mountPage([work(3, 'Mort')]);
    await flushPromises();

    expect(page.find('[data-test="remove-work"]').exists()).toBe(false);
    expect(page.find('[data-test="reorder-works"]').exists()).toBe(false);
  });

  it('keeps the work actions out of the card title, whose text never wraps, so they wrap on a phone', async () => {
    const { page } = mountPage(two);
    await flushPromises();

    const actions = page.get('[data-test="work-actions"]');
    expect(actions.classes()).toContain('flex-wrap');
    expect(actions.find('[data-test="add-multiple-works"]').exists()).toBe(true);
    expect(actions.find('[data-test="reorder-works"]').exists()).toBe(true);
    expect(page.find('.v-card-title [data-test="add-work"]').exists()).toBe(false);
  });

  it('offers Remove on every work and Reorder when there are two', async () => {
    const { page } = mountPage(two);
    await flushPromises();

    await expandAll(page);
    expect(page.findAll('[data-test="remove-work"]')).toHaveLength(2);
    expect(page.find('[data-test="reorder-works"]').exists()).toBe(true);
  });

  it('asks first, naming the work, and does nothing on Cancel', async () => {
    const { page, del } = mountPage(two);
    await flushPromises();

    await expandAll(page);
    await page.findAll('[data-test="remove-work"]')[1]!.trigger('click');
    const dialog = page.get('[data-test="remove-work-dialog"]').text();
    expect(dialog).toContain('Remove this work?');
    expect(dialog).toContain('"Sourcery" will be detached from this book. If it\'s not attached to any other book, it\'ll be deleted.');

    await page.get('[data-test="remove-work-cancel"]').trigger('click');
    expect(page.find('[data-test="remove-work-dialog"]').exists()).toBe(false);
    expect(del).not.toHaveBeenCalled();
  });

  it('deletes the work once confirmed, then reloads the book', async () => {
    const { page, get, del } = mountPage(two);
    await flushPromises();
    const before = bookLoads(get);

    await expandAll(page);
    await page.findAll('[data-test="remove-work"]')[1]!.trigger('click');
    await page.get('[data-test="remove-work-confirm"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/books/{bookId}/works/{workId}', { params: { path: { bookId: 9, workId: 4 } } });
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="remove-work-dialog"]').exists()).toBe(false);
    expect(page.get('[data-test="notice"]').text()).toContain('Work removed');
  });

  it('says the work is gone on a 404, and reloads', async () => {
    const { page, get } = mountPage(two, vi.fn().mockResolvedValue(answer(404, { detail: 'That work is not on this book.' })));
    await flushPromises();
    const before = bookLoads(get);

    await expandAll(page);
    await page.findAll('[data-test="remove-work"]')[0]!.trigger('click');
    await page.get('[data-test="remove-work-confirm"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('That work is no longer on this book');
    expect(bookLoads(get)).toBe(before + 1);
  });

  it('shows the server reason for a refusal', async () => {
    const { page } = mountPage(two, vi.fn().mockResolvedValue(answer(409, { detail: 'A book must keep at least one work.' })));
    await flushPromises();

    await expandAll(page);
    await page.findAll('[data-test="remove-work"]')[0]!.trigger('click');
    await page.get('[data-test="remove-work-confirm"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('A book must keep at least one work.');
  });

  it('reloads the book after the order is saved', async () => {
    const put = vi.fn().mockResolvedValue(answer(204, undefined));
    const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith(two)) : answer(200, [])));
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, PUT: put, POST: vi.fn(), DELETE: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();
    const before = bookLoads(get);

    await page.get('[data-test="reorder-works"]').trigger('click');
    await page.findAll('[data-test="move-down"]')[0]!.trigger('click');
    await page.get('[data-test="reorder-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/works/order', {
      params: { path: { bookId: 9 } },
      body: { workIds: [4, 3] },
    });
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="reorder-dialog"]').exists()).toBe(false);
  });

  it('offers Add work even for a book with one work, and reloads the book after a work is added', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { workId: 8 }));
    const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith([work(3, 'Mort')])) : answer(200, [])));
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: post, DELETE: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();
    const before = bookLoads(get);

    await page.get('[data-test="add-work"]').trigger('click');
    await page.get('[data-test="work-title"] input').setValue('Eric');
    await page.get('[data-test="contributor-name"] input').setValue('Jo Editor');
    await page.get('[data-test="contributor-add"]').trigger('click');
    await page.get('[data-test="add-work-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works', expect.objectContaining({
      params: { path: { bookId: 9 } },
    }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="add-work-dialog"]').exists()).toBe(false);
  });

  it('opens Contents with the first work author, then reloads with a notice naming skipped lines', async () => {
    const post = vi.fn((path: string) => Promise.resolve(path === '/api/books/contents/parse'
      ? answer(200, { lines: [{ title: 'Mort', author: null }, { title: 'Eric', author: null }] })
      : answer(200, { added: 1, skipped: 1 })));
    const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith([work(3, 'Mort')])) : answer(200, [])));
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: post, DELETE: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();
    const before = bookLoads(get);

    await page.get('[data-test="contents-open"]').trigger('click');
    expect((page.get('[data-test="contents-default-author"] input').element as HTMLInputElement).value)
      .toBe('Terry Pratchett');
    await page.get('[data-test="contents-text"] textarea').setValue('Mort\nEric');
    await page.get('[data-test="contents-read"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="contents-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works/contents', expect.objectContaining({
      params: { path: { bookId: 9 } },
    }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="contents-dialog"]').exists()).toBe(false);
    expect(page.get('[data-test="notice"]').text()).toContain('Added 1 work to the book, skipped 1 already on it.');
  });

  it('opens the Add multiple works dialog, then reloads the book with a notice after it saves', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { added: 2 }));
    const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith([work(3, 'Mort')])) : answer(200, [])));
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: post, DELETE: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();
    const before = bookLoads(get);

    await page.get('[data-test="add-multiple-works"]').trigger('click');
    await page.get('[data-test="row-title"] input').setValue('Eric');
    await page.get('[data-test="add-multiple-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works/batch', expect.objectContaining({
      params: { path: { bookId: 9 } },
    }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.find('[data-test="add-multiple-works-dialog"]').exists()).toBe(false);
    expect(page.get('[data-test="notice"]').text()).toContain('Added 2 works to the book.');
  });
});
