import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AddMultipleWorksDialog from './AddMultipleWorksDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const found = [
  { id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', firstPublishedYear: 1987, bookCount: 1 },
];

function open(post = vi.fn().mockResolvedValue(answer(200, { added: 2 }))) {
  const get = vi.fn((path: string) => Promise.resolve(
    path === '/api/genres/options'
      ? answer(200, [{ id: 2, name: 'Fantasy', parentId: null }])
      : answer(200, found)));
  const page = mount(AddMultipleWorksDialog, {
    props: { bookId: 9, modelValue: true, client: { GET: get, POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, post };
}

const save = (page: ReturnType<typeof mount>) => page.get('[data-test="add-multiple-save"]');
const rowInput = (page: ReturnType<typeof mount>, index: number, key: string) =>
  page.findAll('[data-test="collection-row"]')[index]!.get(`[data-test="${key}"] input`);

describe('AddMultipleWorksDialog', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('starts with one row and Save disabled at zero works', async () => {
    const { page } = open();
    await flushPromises();

    expect(page.findAll('[data-test="collection-row"]')).toHaveLength(1);
    expect(save(page).text()).toBe('Save 0 works');
    expect(save(page).attributes('disabled')).toBeDefined();
  });

  it('counts rows with a title, adds rows on request and removes them', async () => {
    const { page } = open();
    await flushPromises();

    await rowInput(page, 0, 'row-title').setValue('Eric');
    expect(save(page).text()).toBe('Save 1 work');
    expect(save(page).attributes('disabled')).toBeUndefined();

    await page.get('[data-test="add-row"]').trigger('click');
    await rowInput(page, 1, 'row-title').setValue('Sourcery');
    expect(save(page).text()).toBe('Save 2 works');

    await page.findAll('[data-test="remove-row"]')[1]!.trigger('click');
    expect(page.findAll('[data-test="collection-row"]')).toHaveLength(1);
  });

  it('searches with the book id and opens a new row when the last row attaches a work', async () => {
    const { page, get, post } = open();
    await flushPromises();

    await rowInput(page, 0, 'row-title').setValue('Mor');
    await vi.advanceTimersByTimeAsync(300);
    await flushPromises();
    expect(get).toHaveBeenCalledWith('/api/works/search', { params: { query: { q: 'Mor', bookId: 9 } } });

    await page.get('[data-test="row-suggestion"]').trigger('click');
    await flushPromises();

    expect(page.findAll('[data-test="collection-row"]')).toHaveLength(2);
    expect(save(page).text()).toBe('Save 1 work');
    await save(page).trigger('click');
    await flushPromises();
    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works/batch', {
      params: { path: { bookId: 9 } },
      body: expect.objectContaining({
        rows: [
          expect.objectContaining({ attachedWorkId: 3, title: null }),
          expect.objectContaining({ attachedWorkId: null, title: null }),
        ],
      }),
    });
  });

  it('sends the new rows with the shared author, then closes and reports the count', async () => {
    const { page, post } = open();
    await flushPromises();

    await page.get('[data-test="single-author"] input').setValue(true);
    await page.get('[data-test="single-genre"] input').setValue(true);
    await page.get('[data-test="shared-authors"] input').setValue('Terry Pratchett');
    await page.get('[data-test="shared-authors"] input').trigger('keydown', { key: 'Enter' });
    await rowInput(page, 0, 'row-title').setValue('Eric');
    await page.get('[data-test="add-row"]').trigger('click');
    await rowInput(page, 1, 'row-title').setValue('Sourcery');
    await rowInput(page, 1, 'row-first-published').setValue('1988');
    await save(page).trigger('click');
    await flushPromises();

    const call = post.mock.calls[0]!;
    expect(call[0]).toBe('/api/books/{bookId}/works/batch');
    const body = (call[1] as { body: Record<string, unknown> }).body;
    expect(body).toMatchObject({ singleAuthor: true, singleGenre: true, sharedGenreIds: null });
    expect(body.sharedAuthors).toEqual(['Terry Pratchett']);
    expect(body.rows).toEqual([
      expect.objectContaining({ title: 'Eric', authors: null, genreIds: null }),
      expect.objectContaining({ title: 'Sourcery', firstPublished: '1988' }),
    ]);
    expect(page.emitted('saved')).toEqual([[2]]);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('shows the server reason and stays open', async () => {
    const reason = { errors: { 'rows[0].authors': ['Add an author or another contributor.'] } };
    const { page } = open(vi.fn().mockResolvedValue(answer(400, reason)));
    await flushPromises();

    await rowInput(page, 0, 'row-title').setValue('Eric');
    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Add an author or another contributor.');
    expect(page.emitted('saved')).toBeUndefined();
    expect(page.emitted('update:modelValue')).toBeUndefined();
  });

  it('says there was nothing to add when the server added none, and stays open', async () => {
    const { page } = open(vi.fn().mockResolvedValue(answer(200, { added: 0 })));
    await flushPromises();

    await rowInput(page, 0, 'row-title').setValue('Eric');
    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-info"]').text())
      .toContain('Nothing to add — every row was either empty or already attached to this book.');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('disables Save while the request is in flight', async () => {
    let finish: (value: unknown) => void = () => undefined;
    const post = vi.fn().mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    const { page } = open(post);
    await flushPromises();

    await rowInput(page, 0, 'row-title').setValue('Eric');
    await save(page).trigger('click');
    expect(save(page).attributes('disabled')).toBeDefined();

    finish(answer(200, { added: 1 }));
    await flushPromises();
    expect(page.emitted('saved')).toEqual([[1]]);
  });
});
