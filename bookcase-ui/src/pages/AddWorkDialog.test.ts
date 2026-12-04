import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AddWorkDialog from './AddWorkDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const found = [
  { id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', firstPublishedYear: 1987, bookCount: 1 },
  { id: 4, title: 'Mortal Engines', subtitle: null, authorName: 'Philip Reeve', firstPublishedYear: null, bookCount: 2 },
];

function open(post = vi.fn().mockResolvedValue(answer(200, { title: 'Mort' }))) {
  const get = vi.fn((path: string) => Promise.resolve(
    path === '/api/genres/options'
      ? answer(200, [{ id: 2, name: 'Fantasy', parentId: null }])
      : answer(200, found)));
  const page = mount(AddWorkDialog, {
    props: { bookId: 9, modelValue: true, client: { GET: get, POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, post };
}

const input = (page: ReturnType<typeof mount>, key: string) => page.get(`[data-test="${key}"] input`);
const save = (page: ReturnType<typeof mount>) => page.get('[data-test="add-work-save"]');

async function typeTitle(page: ReturnType<typeof mount>, text: string) {
  await input(page, 'work-title').setValue(text);
  await vi.advanceTimersByTimeAsync(300);
  await flushPromises();
}

describe('AddWorkDialog', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('does not search for one character', async () => {
    const { page, get } = open();
    await flushPromises();

    await typeTitle(page, 'M');

    expect(get).not.toHaveBeenCalledWith('/api/works/search', expect.anything());
    expect(page.find('[data-test="work-suggestions"]').exists()).toBe(false);
  });

  it('searches with the book id and shows title, year, author and book count', async () => {
    const { page, get } = open();
    await flushPromises();

    await typeTitle(page, 'Mor');

    expect(get).toHaveBeenCalledWith('/api/works/search', { params: { query: { q: 'Mor', bookId: 9 } } });
    const rows = page.findAll('[data-test="work-suggestion"]');
    expect(rows[0]!.text()).toContain('Mort (1987)');
    expect(rows[0]!.text()).toContain('Terry Pratchett · in 1 book');
    expect(rows[1]!.text()).toContain('Mortal Engines');
    expect(rows[1]!.text()).toContain('Philip Reeve · in 2 books');
    expect(page.find('[aria-label="Attach Mort"]').exists()).toBe(true);
  });

  it('attaches the picked work, then closes and says so', async () => {
    const { page, post } = open();
    await flushPromises();
    await typeTitle(page, 'Mor');

    await page.get('[aria-label="Attach Mort"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works/attach', {
      params: { path: { bookId: 9 } },
      body: { workId: 3 },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('shows the server reason when the attach is refused, and stays open', async () => {
    const { page } = open(vi.fn().mockResolvedValue(answer(404, { detail: 'already on this book' })));
    await flushPromises();
    await typeTitle(page, 'Mor');

    await page.get('[aria-label="Attach Mort"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('already on this book');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('keeps Save disabled until there is a title and an author or contributor', async () => {
    const { page } = open();
    await flushPromises();
    expect(save(page).attributes('disabled')).toBeDefined();

    await typeTitle(page, 'Eric');
    expect(save(page).attributes('disabled')).toBeDefined();

    await input(page, 'contributor-name').setValue('Jo Editor');
    await page.get('[data-test="contributor-add"]').trigger('click');
    expect(save(page).attributes('disabled')).toBeUndefined();

    await input(page, 'work-title').setValue('  ');
    expect(save(page).attributes('disabled')).toBeDefined();
  });

  it('creates a new work with the form as the server expects it', async () => {
    const { page, post } = open(vi.fn().mockResolvedValue(answer(201, { workId: 8 })));
    await flushPromises();

    await typeTitle(page, 'Eric');
    await input(page, 'work-subtitle').setValue('A tale');
    await input(page, 'work-first-published').setValue('Oct 1990');
    await input(page, 'contributor-name').setValue('Josh Kirby');
    await page.get('[data-test="contributor-add"]').trigger('click');
    await save(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works', {
      params: { path: { bookId: 9 } },
      body: {
        title: 'Eric',
        subtitle: 'A tale',
        authors: [],
        contributors: [{ name: 'Josh Kirby', role: 'Editor' }],
        firstPublished: 'Oct 1990',
        genreIds: [],
      },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('shows the first field error from the server and stays open', async () => {
    const { page } = open(vi.fn().mockResolvedValue(
      answer(400, { errors: { firstPublished: ['Couldn\'t read that date.'] } })));
    await flushPromises();
    await typeTitle(page, 'Eric');
    await input(page, 'contributor-name').setValue('Jo Editor');
    await page.get('[data-test="contributor-add"]').trigger('click');

    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Couldn\'t read that date.');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('says so when the server cannot be reached', async () => {
    const { page } = open(vi.fn().mockRejectedValue(new Error('offline')));
    await flushPromises();
    await typeTitle(page, 'Eric');
    await input(page, 'contributor-name').setValue('Jo Editor');
    await page.get('[data-test="contributor-add"]').trigger('click');

    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Check your connection');
  });
});
