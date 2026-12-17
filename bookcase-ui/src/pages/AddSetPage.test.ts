import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import AddSetPage from './AddSetPage.vue';
import SeriesPicker from './SeriesPicker.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

type Mock = ReturnType<typeof vi.fn>;

function answer(status: number, data?: unknown, error?: unknown) {
  const response = new Response(null, { status });
  return status >= 200 && status < 300 ? { data, response } : { error, response };
}

const preview = { count: 178, existingVolumes: [7, 41], firstTitle: 'Comics, Volume 1', lastTitle: 'Comics, Volume 180' };

function makeGet() {
  return vi.fn().mockImplementation((path: string) =>
    Promise.resolve(
      path === '/api/series/options'
        ? answer(200, [{ id: 5, name: 'Comics' }])
        : answer(200, [{ id: 1, name: 'Penguin' }]),
    ),
  );
}

async function mountPage(calls: { get?: Mock; post?: Mock } = {}, url = '/series/add-set') {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/series/add-set', component: { render: () => null } },
      { path: '/series/:id', component: { render: () => null } },
    ],
  });
  await router.push(url);
  const push = vi.spyOn(router, 'push');
  const client = { GET: calls.get ?? makeGet(), POST: calls.post } as unknown as ApiClient;
  const page = mount(AddSetPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return { page, push };
}

async function typeRange(page: Awaited<ReturnType<typeof mountPage>>['page'], text: string) {
  await page.get('[data-test="range"] input').setValue(text);
  await vi.advanceTimersByTimeAsync(300);
  await flushPromises();
}

async function addContributor(page: Awaited<ReturnType<typeof mountPage>>['page']) {
  await page.get('[data-test="contributor-name"] input').setValue('Ann Author');
  await page.get('[data-test="add-contributor"]').trigger('click');
}

function newSeries(page: Awaited<ReturnType<typeof mountPage>>['page'], name: string) {
  page.getComponent(SeriesPicker).vm.$emit('update:seriesName', name);
}

describe('AddSetPage', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('renders the form with the confirm button disabled', async () => {
    const { page } = await mountPage();

    expect(page.get('h1').text()).toBe('Add a set');
    for (const field of ['range', 'type', 'total', 'contributor-name', 'publisher', 'format', 'condition', 'category', 'cover-url']) {
      expect(page.find(`[data-test="${field}"]`).exists(), field).toBe(true);
    }
    expect(page.get('[data-test="range"]').text()).toContain('1 to 180 except 7, 41');
    expect(page.get('[data-test="confirm"]').attributes('disabled')).toBeDefined();
  });

  it('fills an existing series by name (any case) and the range from the query', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, preview));
    const { page } = await mountPage({ post }, '/series/add-set?seriesName=%20comics%20&range=2-7');
    await vi.advanceTimersByTimeAsync(300);
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/book-sets/preview', { body: { seriesId: 5, seriesName: null, range: '2-7' } });
    expect((page.get('[data-test="range"] input').element as HTMLInputElement).value).toBe('2-7');
  });

  it('puts an unknown series name in as a new series', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, preview));
    await mountPage({ post }, '/series/add-set?seriesName=Minerva%20Library&range=3');
    await vi.advanceTimersByTimeAsync(300);
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/book-sets/preview', {
      body: { seriesId: null, seriesName: 'Minerva Library', range: '3' },
    });
  });

  it('ignores repeated query values and prefers seriesId', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, preview));
    await mountPage({ post }, '/series/add-set?seriesName=A&seriesName=B&range=1&range=2');
    await vi.advanceTimersByTimeAsync(300);
    await flushPromises();
    expect(post).not.toHaveBeenCalled();

    const other = vi.fn().mockResolvedValue(answer(200, preview));
    await mountPage({ post: other }, '/series/add-set?seriesId=5&seriesName=Other&range=4');
    await vi.advanceTimersByTimeAsync(300);
    await flushPromises();
    expect(other).toHaveBeenCalledWith('/api/book-sets/preview', { body: { seriesId: 5, seriesName: null, range: '4' } });
  });

  it('says a set cannot be added when the series list does not load', async () => {
    const get = vi.fn().mockImplementation((path: string) =>
      Promise.resolve(path === '/api/series/options' ? answer(500) : answer(200, [])),
    );
    const { page } = await mountPage({ get });

    expect(page.get('[data-test="series"]').text()).toContain('so a set cannot be added');
    expect(page.get('[data-test="series"]').text()).not.toContain('save without a series');
  });

  it('previews the count and the skipped volumes, then names the count on the button', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, preview));
    const { page } = await mountPage({ post }, '/series/add-set?seriesId=5');

    await typeRange(page, '1 to 180 except 7, 41');
    await addContributor(page);

    expect(post).toHaveBeenCalledWith('/api/book-sets/preview', {
      body: { seriesId: 5, seriesName: null, range: '1 to 180 except 7, 41' },
    });
    expect(page.get('[data-test="preview-summary"]').text()).toBe('This adds 178 books.');
    expect(page.get('[data-test="preview-titles"]').text()).toContain('Comics, Volume 1');
    expect(page.get('[data-test="preview-titles"]').text()).toContain('Comics, Volume 180');
    expect(page.get('[data-test="preview-skipped"]').text()).toContain('7, 41');
    expect(page.get('[data-test="confirm"]').text()).toBe('Add 178 books');
    expect(page.get('[data-test="confirm"]').attributes('disabled')).toBeUndefined();
  });

  it('keeps only the answer to the latest range', async () => {
    let first: (value: unknown) => void = () => undefined;
    const post = vi
      .fn()
      .mockReturnValueOnce(new Promise((resolve) => (first = resolve)))
      .mockResolvedValueOnce(answer(200, { ...preview, count: 3, existingVolumes: [] }));
    const { page } = await mountPage({ post }, '/series/add-set?seriesId=5');

    await typeRange(page, '1-10');
    await typeRange(page, '1-3');
    first(answer(200, preview));
    await flushPromises();

    expect(page.get('[data-test="preview-summary"]').text()).toBe('This adds 3 books.');
  });

  it('posts the set for a new series and goes to the series page', async () => {
    const post = vi.fn().mockImplementation((path: string) =>
      Promise.resolve(path === '/api/book-sets/preview' ? answer(200, preview) : answer(201, { seriesId: 12, added: 178 })),
    );
    const { page, push } = await mountPage({ post });

    newSeries(page, 'Comics');
    await addContributor(page);
    await typeRange(page, '1-180');
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/book-sets', {
      body: {
        seriesId: null,
        seriesName: 'Comics',
        seriesType: 'Series',
        expectedCount: null,
        contributors: [{ name: 'Ann Author', role: 'Author' }],
        publisherName: null,
        format: 'Hardcover',
        condition: 'Good',
        coverUrl: null,
        category: 'Fiction',
        range: '1-180',
      },
    });
    expect(push).toHaveBeenCalledWith('/series/12');
  });

  it('does not add without a contributor', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, preview));
    const { page } = await mountPage({ post }, '/series/add-set?seriesId=5');

    await typeRange(page, '1-3');

    expect(page.get('[data-test="confirm"]').attributes('disabled')).toBeDefined();
  });

  it('says beside Add what is missing, with a way to each field', async () => {
    const { page } = await mountPage();

    const notice = page.get('[data-test="error"]');
    expect(notice.attributes('role')).toBe('alert');
    expect(notice.text()).toContain('Pick a series, or type a name for a new one.');
    expect(notice.text()).toContain('Add at least one author or editor.');
    expect(page.findAll('[data-test="go-to-field"]').map((button) => button.text())).toEqual(['Go to Series', 'Go to Author or editor']);
  });

  it('asks for the volumes when the series is set and no new book would be added', async () => {
    const { page } = await mountPage({}, '/series/add-set?seriesId=5');

    expect(page.get('[data-test="error"]').text()).toContain('Enter the volumes you own, such as 1-22.');
    expect(page.findAll('[data-test="go-to-field"]').map((button) => button.text())).toContain('Go to Volumes you own');
  });

  it('names a bad total and a bad cover address beside Add', async () => {
    const { page } = await mountPage();

    await page.get('[data-test="total"] input').setValue('0');
    await page.get('[data-test="cover-url"] input').setValue('ftp://x');

    const notice = page.get('[data-test="error"]');
    expect(notice.text()).toContain('Use a whole number of 1 or more.');
    expect(notice.text()).toContain('Use a web address starting with https://.');
  });

  it('shows the server problem for an unreadable range', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, undefined, { detail: 'Volumes could not be read from "x".' }));
    const { page } = await mountPage({ post }, '/series/add-set?seriesId=5');

    await typeRange(page, 'x');

    expect(page.get('[data-test="preview-problem"]').text()).toContain('Volumes could not be read');
    expect(page.find('[data-test="preview-summary"]').exists()).toBe(false);
  });

  it('shows the problem when the add fails and stays on the page', async () => {
    const post = vi.fn().mockImplementation((path: string) =>
      Promise.resolve(
        path === '/api/book-sets/preview' ? answer(200, preview) : answer(409, undefined, { detail: 'A series named "Comics" already exists.' }),
      ),
    );
    const { page, push } = await mountPage({ post }, '/series/add-set?seriesId=5');

    await typeRange(page, '1-3');
    await addContributor(page);
    await page.get('[data-test="form"]').trigger('submit');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toContain('already exists');
    expect(page.get('[data-test="error"]').attributes('role')).toBe('alert');
    expect(push).not.toHaveBeenCalled();
  });
});
