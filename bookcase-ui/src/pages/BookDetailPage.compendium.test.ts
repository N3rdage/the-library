import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const work = (id: number, title: string, authorName = 'Terry Pratchett') => ({
  id,
  title,
  subtitle: `${title} subtitle`,
  authorName,
  leadAuthorId: 5,
  firstPublishedDisplay: '1987',
  genres: ['Fantasy'],
  synopsis: { text: `${title} words.`, source: 'Manual' },
});

function bookWith(works: object[], coverUrl: string | null = null) {
  return {
    id: 9,
    title: 'Omnibus',
    category: 'Fiction',
    status: 'Read',
    rating: 4,
    notes: null,
    coverUrl,
    dateAdded: '2026-01-02T00:00:00Z',
    works,
    editions: [],
    tags: [],
    series: null,
    synopsis: null,
  };
}

async function mountPage(works: object[], coverUrl: string | null = null) {
  const get = vi.fn<(path: string) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, bookWith(works, coverUrl)) : answer(200, [])));
  const stub = { template: '<div />' };
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/library', name: 'library', component: stub },
      { path: '/authors/:id', component: stub },
    ],
  });
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: vi.fn(), DELETE: vi.fn() } as never },
    global: { plugins: [createBookcaseVuetify(), router] },
  });
  await flushPromises();
  return page;
}

const many = (count: number) => Array.from({ length: count }, (_, i) => work(i + 1, `Story ${i + 1}`, i === 2 ? 'Neil Gaiman' : 'Terry Pratchett'));

describe('BookDetailPage compendium works', () => {
  it('shows the work count beside the title', async () => {
    const page = await mountPage(many(3));

    expect(page.text()).toContain('Works in this book');
    expect(page.get('[data-test="work-count"]').text()).toBe('3');
  });

  it('collapses each row to a title and author, and expands on click', async () => {
    const page = await mountPage(many(3));

    const toggle = page.findAll('[data-test="work-toggle"]')[0]!;
    expect(toggle.text()).toContain('Story 1');
    expect(toggle.text()).toContain('Terry Pratchett');
    expect(toggle.attributes('aria-expanded')).toBe('false');
    expect(page.find('[data-test="edit-work"]').exists()).toBe(false);

    await toggle.trigger('click');
    expect(toggle.attributes('aria-expanded')).toBe('true');
    const row = page.findAll('[data-test="work"]')[0]!;
    expect(row.text()).toContain('Story 1 subtitle');
    expect(row.text()).toContain('First published: 1987');
    expect(row.text()).toContain('Fantasy');
    expect(row.text()).toContain('Story 1 words.');
    expect(row.find('[data-test="edit-work"]').exists()).toBe(true);
    expect(row.find('[data-test="remove-work"]').exists()).toBe(true);
    expect(row.get('[data-test="author-link"]').attributes('href')).toBe('/authors/5');

    await toggle.trigger('click');
    expect(page.find('[data-test="edit-work"]').exists()).toBe(false);
  });

  it('lets several rows stay open at once', async () => {
    const page = await mountPage(many(3));

    const toggles = page.findAll('[data-test="work-toggle"]');
    await toggles[0]!.trigger('click');
    await toggles[1]!.trigger('click');

    expect(page.findAll('[data-test="edit-work"]')).toHaveLength(2);
  });

  it('offers the filter only above ten works', async () => {
    expect((await mountPage(many(10))).find('[data-test="work-filter"]').exists()).toBe(false);

    const page = await mountPage(many(11));
    const filter = page.get('[data-test="work-filter"] input');
    expect(filter.attributes('placeholder')).toBe('Filter by title or author...');
  });

  it('filters by title and by author, ignoring case', async () => {
    const page = await mountPage(many(11));
    const filter = page.get('[data-test="work-filter"] input');

    await filter.setValue('STORY 11');
    expect(page.findAll('[data-test="work"]')).toHaveLength(1);

    await filter.setValue('gaiman');
    const rows = page.findAll('[data-test="work"]');
    expect(rows).toHaveLength(1);
    expect(rows[0]!.text()).toContain('Story 3');
  });

  it('says so when nothing matches the filter', async () => {
    const page = await mountPage(many(11));

    await page.get('[data-test="work-filter"] input').setValue('zzz');

    expect(page.findAll('[data-test="work"]')).toHaveLength(0);
    expect(page.get('[data-test="no-works-match"]').text()).toBe('No works match "zzz".');
  });

  it('drops a typed filter once removing a work hides the filter box', async () => {
    let works = many(11);
    const get = vi.fn<(path: string) => Promise<unknown>>((path) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith(works)) : answer(200, [])));
    const del = vi.fn(() => {
      works = many(10);
      return Promise.resolve(answer(200, { title: 'Story 11' }));
    });
    const stub = { template: '<div />' };
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/library', name: 'library', component: stub },
        { path: '/authors/:id', component: stub },
      ],
    });
    const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };
    const page = mount(BookDetailPage, {
      props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: vi.fn(), DELETE: del } as never },
      global: { plugins: [createBookcaseVuetify(), router], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    await page.get('[data-test="work-filter"] input').setValue('Story 11');
    await page.get('[data-test="work-toggle"]').trigger('click');
    await page.get('[data-test="remove-work"]').trigger('click');
    await page.get('[data-test="remove-work-confirm"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledOnce();
    expect(page.find('[data-test="work-filter"]').exists()).toBe(false);
    expect(page.findAll('[data-test="work"]')).toHaveLength(10);
    expect(page.find('[data-test="no-works-match"]').exists()).toBe(false);
  });

  it('keeps the single-work layout flat, with no row toggle or count', async () => {
    const page = await mountPage([work(3, 'Mort')]);

    expect(page.text()).toContain('Work');
    expect(page.text()).not.toContain('Works in this book');
    expect(page.find('[data-test="work-count"]').exists()).toBe(false);
    expect(page.find('[data-test="work-toggle"]').exists()).toBe(false);
    expect(page.find('[data-test="work-filter"]').exists()).toBe(false);
    expect(page.find('[data-test="edit-work"]').exists()).toBe(true);
    expect(page.get('[data-test="work-synopsis"]').text()).toContain('Mort words.');
  });
});

describe('BookDetailPage header', () => {
  it('shows the author under the title for a single work', async () => {
    const page = await mountPage([work(3, 'Mort')]);

    expect(page.get('[data-test="author-line"]').text()).toBe('Terry Pratchett');
  });

  it('adds the count of the other authors on a compendium', async () => {
    const page = await mountPage(many(4));

    expect(page.get('[data-test="author-line"]').text()).toBe('Terry Pratchett (+ 3 more)');
  });

  it('has no author line without works or without an author name', async () => {
    expect((await mountPage([])).find('[data-test="author-line"]').exists()).toBe(false);
    expect((await mountPage([work(3, 'Mort', '')])).find('[data-test="author-line"]').exists()).toBe(false);
  });

  it('shows a placeholder tile when the book has no cover', async () => {
    const page = await mountPage([work(3, 'Mort')]);

    expect(page.get('[data-test="no-cover"]').attributes('aria-label')).toBe('No cover');
    expect(page.find('[data-test="cover"]').exists()).toBe(false);
  });

  it('shows the cover image when there is one', async () => {
    const page = await mountPage([work(3, 'Mort')], 'https://covers.example/mort.jpg');

    expect(page.find('[data-test="cover"]').exists()).toBe(true);
    expect(page.find('[data-test="no-cover"]').exists()).toBe(false);
  });
});
