import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import SeriesEditPage from './SeriesEditPage.vue';
import SeriesBooksCard from './SeriesBooksCard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

type Mock = ReturnType<typeof vi.fn>;

const foundation = {
  id: 5,
  name: 'Foundation',
  author: 'Isaac Asimov',
  type: 'Series',
  expectedCount: 7,
  description: 'Galactic empire.',
  books: [],
};

function answer(status: number, data?: unknown, error?: unknown) {
  const response = new Response(null, { status });
  return status >= 200 && status < 300 ? { data, response } : { error, response };
}

async function mountPage(id: string | undefined, calls: { get?: Mock; post?: Mock; put?: Mock; del?: Mock } = {}) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/series', component: { render: () => null } },
      { path: '/series/new', component: { render: () => null } },
      { path: '/series/:id', component: { render: () => null } },
      { path: '/series/:id/edit', component: { render: () => null } },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push(id === undefined ? '/series/new' : `/series/${id}`);
  const push = vi.spyOn(router, 'push');
  const client = { GET: calls.get, POST: calls.post, PUT: calls.put, DELETE: calls.del } as unknown as ApiClient;
  const page = mount(SeriesEditPage, {
    props: { id, client },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { page, push };
}

const loadedGet = () => vi.fn().mockResolvedValue(answer(200, foundation));

describe('SeriesEditPage', () => {
  it('opens the series order help from the button beside the title', async () => {
    // Vuetify positions an open dialog from the visual viewport, which jsdom lacks.
    vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
    const { page } = await mountPage(undefined, {});

    expect(document.body.querySelector('[data-test="help-dialog"]')).toBeNull();
    await page.get('[aria-label="Help"]').trigger('click');
    await flushPromises();

    const dialog = document.body.querySelector('[data-test="help-dialog"]');
    expect(dialog?.textContent).toContain('The # box on each book is its position in the series.');
    expect(dialog?.textContent).toContain('sorts after the numbered books');
    page.unmount();
    vi.unstubAllGlobals();
  });

  it('creates a series and goes to its page', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { id: 12 }));
    const { page, push } = await mountPage(undefined, { post });

    expect(page.get('h1').text()).toBe('New series');
    expect(page.find('[data-test="delete"]').exists()).toBe(false);
    await page.get('[data-test="name"] input').setValue(' Dune ');
    await page.get('[data-test="author"] input').setValue('Frank Herbert');
    await page.get('[data-test="expected-count"] input').setValue('6');
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/series', {
      body: { name: 'Dune', author: 'Frank Herbert', type: 'Series', expectedCount: 6, description: null },
    });
    expect(push).toHaveBeenCalledWith('/series/12/edit');
    expect(page.get('[data-test="back"]').attributes('href')).toBe('/app/series');
  });

  it('cancels back to the reading page and caps the description at 4000 characters', async () => {
    const put = vi.fn().mockResolvedValue(answer(204));
    const { page } = await mountPage('5', { get: loadedGet(), put });

    expect(page.get('[data-test="back"]').attributes('href')).toBe('/app/series/5');
    const box = page.get('[data-test="description"] textarea');
    expect(box.attributes('maxlength')).toBe('4000');
    expect(page.get('[data-test="description"]').text()).toContain('/ 4000');
    await box.setValue('x'.repeat(4001));
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();
    expect(put).not.toHaveBeenCalled();
    expect(page.get('[data-test="description"]').text()).toContain('At most 4000 characters.');
  });

  it('loads a series into the form and shows the saved message after saving', async () => {
    const put = vi.fn().mockResolvedValue(answer(204));
    const { page } = await mountPage('5', { get: loadedGet(), put });

    expect(page.get('h1').text()).toBe('Edit series');
    expect((page.get('[data-test="name"] input').element as HTMLInputElement).value).toBe('Foundation');
    expect((page.get('[data-test="expected-count"] input').element as HTMLInputElement).value).toBe('7');
    await page.get('[data-test="name"] input').setValue('Foundation Saga');
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/series/{seriesId}', {
      params: { path: { seriesId: 5 } },
      body: { name: 'Foundation Saga', author: 'Isaac Asimov', type: 'Series', expectedCount: 7, description: 'Galactic empire.' },
    });
    expect(page.get('[data-test="success"]').text()).toContain('Series saved successfully.');
  });

  it('shows the message of a 409 duplicate name', async () => {
    const put = vi.fn().mockResolvedValue(answer(409, undefined, { detail: 'A series named "Dune" already exists.' }));
    const { page } = await mountPage('5', { get: loadedGet(), put });

    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toContain('A series named "Dune" already exists.');
    expect(page.find('[data-test="success"]').exists()).toBe(false);
  });

  it('shows the message of a 400 for a blank name', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, undefined, { errors: { name: ['A name is required.'] } }));
    const { page, push } = await mountPage(undefined, { post });

    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toContain('A name is required.');
    expect(push).not.toHaveBeenCalled();
  });

  it('shows a not-found state with a link back to the list', async () => {
    const get = vi.fn().mockResolvedValue(answer(404, undefined, { detail: 'That series was not found.' }));
    const { page } = await mountPage('99', { get });

    expect(page.get('h1').text()).toBe('Series not found');
    expect(page.get('[data-test="not-found"]').text()).toContain('Back to series');
    expect(page.get('[data-test="back"]').attributes('href')).toBe('/app/series');
    expect(page.find('[data-test="form"]').exists()).toBe(false);
  });

  it('shows a failure when the server cannot be reached', async () => {
    const get = vi.fn().mockRejectedValue(new Error('offline'));
    const { page } = await mountPage('5', { get });

    expect(page.get('[data-test="failed"]').text()).toContain('Could not reach the server');
  });

  it('hides expected books for a collection and sends no count', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, { ...foundation, type: 'Collection', expectedCount: null }));
    const put = vi.fn().mockResolvedValue(answer(204));
    const { page } = await mountPage('5', { get, put });

    expect(page.find('[data-test="expected-count"]').exists()).toBe(false);
    expect(page.get('[data-test="type-help"]').text()).toContain('loose grouping');
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(put.mock.calls[0]?.[1].body).toMatchObject({ type: 'Collection', expectedCount: null });
  });

  it('lets a series switched to a collection save despite a bad count left behind', async () => {
    const put = vi.fn().mockResolvedValue(answer(204));
    const { page } = await mountPage('5', { get: loadedGet(), put });

    await page.get('[data-test="expected-count"] input').setValue('0');
    expect(page.get('[data-test="save"]').attributes('disabled')).toBeDefined();
    await page.findComponent({ name: 'VSelect' }).setValue('Collection');

    expect(page.find('[data-test="expected-count"]').exists()).toBe(false);
    expect(page.get('[data-test="save"]').attributes('disabled')).toBeUndefined();
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(put.mock.calls[0]?.[1].body).toMatchObject({ type: 'Collection', expectedCount: null });
  });

  it('asks before deleting and keeps the series on cancel', async () => {
    const del = vi.fn();
    const { page, push } = await mountPage('5', { get: loadedGet(), del });

    await page.get('[data-test="delete"]').trigger('click');
    expect(page.get('[data-test="confirm-text"]').text()).toBe('Delete this series?');
    await page.get('[data-test="delete-cancel"]').trigger('click');

    expect(page.find('[data-test="confirm-text"]').exists()).toBe(false);
    expect(page.find('[data-test="delete"]').exists()).toBe(true);
    expect(del).not.toHaveBeenCalled();
    expect(push).not.toHaveBeenCalled();
  });

  it('deletes on yes and returns to the list', async () => {
    const del = vi.fn().mockResolvedValue(answer(204));
    const { page, push } = await mountPage('5', { get: loadedGet(), del });

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="delete-yes"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/series/{seriesId}', { params: { path: { seriesId: 5 } } });
    expect(push).toHaveBeenCalledWith('/series');
  });

  const withBooks = (n: number) => ({
    ...foundation,
    books: Array.from({ length: n }, (_, i) => ({
      id: i + 1,
      title: `Book ${i + 1}`,
      author: 'Isaac Asimov',
      seriesOrder: i + 1,
      seriesOrderDisplay: null,
    })),
  });

  it('names the book count in both delete choices', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(3)));
    const { page } = await mountPage('5', { get, del: vi.fn() });

    await page.get('[data-test="delete"]').trigger('click');

    expect(page.get('[data-test="delete-keep"]').text()).toBe('Delete the series, keep its 3 books');
    expect(page.get('[data-test="delete-with-books"]').text()).toBe('Delete the series and its 3 books');
    expect(page.find('[data-test="delete-yes"]').exists()).toBe(false);
  });

  it('names the count the Books card reports after a change on the page', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(3)));
    const { page } = await mountPage('5', { get, del: vi.fn() });

    page.getComponent(SeriesBooksCard).vm.$emit('count', 4);
    await page.get('[data-test="delete"]').trigger('click');

    expect(page.get('[data-test="delete-with-books"]').text()).toBe('Delete the series and its 4 books');
  });

  it('says 1 book for a single book', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(1)));
    const { page } = await mountPage('5', { get, del: vi.fn() });

    await page.get('[data-test="delete"]').trigger('click');

    expect(page.get('[data-test="delete-keep"]').text()).toBe('Delete the series, keep its 1 book');
  });

  it('keeps the books when asked to', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(2)));
    const del = vi.fn().mockResolvedValue(answer(204));
    const { page, push } = await mountPage('5', { get, del });

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="delete-keep"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/series/{seriesId}', { params: { path: { seriesId: 5 } } });
    expect(push).toHaveBeenCalledWith('/series');
  });

  it('deletes the books too when asked to', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(2)));
    const del = vi.fn().mockResolvedValue(answer(204));
    const { page, push } = await mountPage('5', { get, del });

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="delete-with-books"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/series/{seriesId}', {
      params: { path: { seriesId: 5 }, query: { deleteBooks: true } },
    });
    expect(push).toHaveBeenCalledWith('/series');
  });

  it('shows the problem when a lent book refuses the delete', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, withBooks(2)));
    const detail = 'These books have a copy lent out: Dune. Return the loans first, or keep the books.';
    const del = vi.fn().mockResolvedValue(answer(409, undefined, { detail }));
    const { page, push } = await mountPage('5', { get, del });

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="delete-with-books"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toContain(detail);
    expect(push).not.toHaveBeenCalled();
  });
});
