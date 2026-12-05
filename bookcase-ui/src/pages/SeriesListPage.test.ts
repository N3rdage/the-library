import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import type { ComponentPublicInstance } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import SeriesListPage from './SeriesListPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const foundation = { id: 1, name: 'Foundation', author: 'Isaac Asimov', type: 'Series', bookCount: 3, expectedCount: 7 };
const complete = { id: 2, name: 'Dune', author: 'Frank Herbert', type: 'Series', bookCount: 6, expectedCount: 6 };
const anthology = { id: 3, name: 'Best of Year', author: null, type: 'Collection', bookCount: 4, expectedCount: null };

function ok(data: unknown) {
  return Promise.resolve({ data, response: new Response(null, { status: 200 }) });
}

async function mountPage(get: ReturnType<typeof vi.fn>, width = 1200) {
  window.innerWidth = width;
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/series', name: 'series', component: SeriesListPage },
      { path: '/series/new', component: { render: () => null } },
      { path: '/series/:id', component: { render: () => null } },
    ],
  });
  await router.push('/series');
  const page = mount(SeriesListPage, {
    props: { client: { GET: get } as unknown as ApiClient },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return page;
}

function queries(get: ReturnType<typeof vi.fn>) {
  return get.mock.calls.map(([, options]) => options.params.query);
}

async function chooseType(page: VueWrapper, value: string) {
  const select = page.getComponent('[data-test="type"]') as VueWrapper<ComponentPublicInstance>;
  select.vm.$emit('update:modelValue', value);
  await flushPromises();
}

function names(page: VueWrapper) {
  return page.findAll('[data-test="row"] [data-test="name"]').map((n) => n.text());
}

describe('SeriesListPage', () => {
  it('lists every series on load with no filters', async () => {
    const get = vi.fn(() => ok([foundation, anthology]));
    const page = await mountPage(get);

    expect(get).toHaveBeenCalledWith('/api/series', expect.anything());
    expect(queries(get)).toEqual([{ search: undefined, type: undefined }]);
    expect(page.find('[data-test="table"]').exists()).toBe(true);
    expect(names(page)).toEqual(['Foundation', 'Best of Year']);
    expect(page.findAll('[data-test="row"] [data-test="author"]').map((a) => a.text())).toEqual(['Isaac Asimov', '—']);
    expect(page.find('[data-test="name"]').attributes('href')).toBe('/app/series/1');
    expect(page.find('[data-test="new-series"]').attributes('href')).toBe('/app/series/new');
  });

  it('shows progress for a series with an expected count and a book count otherwise', async () => {
    const page = await mountPage(vi.fn(() => ok([foundation, complete, anthology])));

    const [short, full, plain] = page.findAll('[data-test="completion"]');
    expect([short, full, plain].map((c) => c?.text())).toEqual(['3 / 7', '6 / 6', '4 books']);
    expect(short?.classes()).toContain('bg-warning');
    expect(full?.classes()).toContain('bg-success');
    expect(plain?.classes()).not.toContain('bg-warning');
    expect(plain?.classes()).not.toContain('bg-success');
  });

  it('searches on Enter, not while typing', async () => {
    const get = vi.fn(() => ok([foundation]));
    const page = await mountPage(get);

    const input = page.find('[data-test="search"] input');
    await input.setValue('  asimov ');
    expect(get).toHaveBeenCalledTimes(1);

    await input.trigger('keydown.enter');
    await flushPromises();
    expect(queries(get)[1]).toEqual({ search: 'asimov', type: undefined });
  });

  it('filters by type as soon as it changes', async () => {
    const get = vi.fn(() => ok([anthology]));
    const page = await mountPage(get);

    await chooseType(page, 'Collection');

    expect(queries(get)[1]).toEqual({ search: undefined, type: 'Collection' });
  });

  it('clears the search and the type and lists everything again', async () => {
    const get = vi.fn(() => ok([foundation]));
    const page = await mountPage(get);
    await page.find('[data-test="search"] input').setValue('asimov');
    await chooseType(page, 'Series');

    await page.find('[data-test="clear"]').trigger('click');
    await flushPromises();

    expect(queries(get).at(-1)).toEqual({ search: undefined, type: undefined });
    expect((page.find('[data-test="search"] input').element as HTMLInputElement).value).toBe('');
  });

  it('shows cards with a placeholder author on a phone', async () => {
    const page = await mountPage(vi.fn(() => ok([anthology])), 500);

    expect(page.find('[data-test="table"]').exists()).toBe(false);
    expect(page.find('[data-test="author"]').text()).toBe('Various / unspecified');
    expect(page.find('[data-test="completion"]').text()).toBe('4 books');
  });

  it('shows an empty state with a link to create the first series', async () => {
    const page = await mountPage(vi.fn(() => ok([])));

    expect(page.find('[data-test="empty"]').text()).toContain('No series or collections found.');
    expect(page.find('[data-test="empty"] a').attributes('href')).toBe('/app/series/new');
  });

  it('says so when the server refuses', async () => {
    const get = vi.fn(() => Promise.resolve({ data: undefined, response: new Response(null, { status: 500 }) }));
    const page = await mountPage(get);

    expect(page.find('[data-test="failed"]').text()).toContain('500');
  });

  it('says so when the server cannot be reached', async () => {
    const page = await mountPage(vi.fn(() => Promise.reject(new Error('offline'))));

    expect(page.find('[data-test="failed"]').text()).toContain('Could not reach the server');
  });
});
