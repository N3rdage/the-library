import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import { VSelect } from 'vuetify/components';
import AuthorDetailPage from './AuthorDetailPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const work = (id: number, title: string, extra: Record<string, unknown> = {}) => ({
  id, title, subtitle: null, writtenAs: null, firstPublishedDisplay: '', seriesName: null,
  seriesType: null, seriesOrderLabel: null, inBooks: [], ...extra,
});

const kingDetail = {
  header: { id: 1, name: 'Stephen King', canonicalAuthorId: null, canonicalName: null },
  detail: {
    works: [
      work(10, 'Carrie', { firstPublishedDisplay: '1974', inBooks: [{ id: 100, title: 'Carrie (Pocket)' }] }),
      work(11, 'Thinner', {
        writtenAs: 'Richard Bachman', subtitle: 'A curse', seriesName: 'Dark Tower', seriesType: 'Collection',
        seriesOrderLabel: '2',
      }),
    ],
    books: [
      { id: 100, title: 'Carrie (Pocket)', coverUrl: 'https://x/c.jpg', editionCount: 2, copyCount: 1 },
      { id: 101, title: 'Thinner', coverUrl: null, editionCount: 1, copyCount: 3 },
    ],
    aliasNames: ['Richard Bachman'],
  },
  canonicalCandidates: [{ id: 5, name: 'Other Author' }, { id: 6, name: 'Third Author' }],
};
const bachmanDetail = {
  header: { id: 2, name: 'Richard Bachman', canonicalAuthorId: 1, canonicalName: 'Stephen King' },
  detail: { works: [], books: [], aliasNames: [] },
  canonicalCandidates: [],
};

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

interface Server {
  get: ReturnType<typeof vi.fn>;
  put: ReturnType<typeof vi.fn>;
  post: ReturnType<typeof vi.fn>;
  client: ApiClient;
}

function serve(
  detail: object | null | ((id: number) => object | null),
  write: unknown = answer(200, { message: 'Done it.' }),
): Server {
  const get = vi.fn().mockImplementation((_path: string, init: { params: { path: { id: number } } }) => {
    const body = typeof detail === 'function' ? detail(init.params.path.id) : detail;
    return Promise.resolve(body === null ? answer(404, { detail: 'Author not found.' }) : answer(200, body));
  });
  const put = vi.fn().mockResolvedValue(write);
  const post = vi.fn().mockResolvedValue(write);
  return { get, put, post, client: { GET: get, PUT: put, POST: post } as unknown as ApiClient };
}

async function mountPage(client: ApiClient, id = '1') {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/authors', name: 'authors', component: { render: () => null } },
      { path: '/authors/:id', name: 'author-detail', component: AuthorDetailPage, props: true },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push(`/authors/${id}`);
  const page = mount(AuthorDetailPage, {
    props: { id, client },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return page;
}

describe('AuthorDetailPage', () => {
  it('shows a canonical author with its chip and alias caption', async () => {
    const server = serve(kingDetail);
    const page = await mountPage(server.client);

    expect(server.get).toHaveBeenCalledWith('/api/authors/{id}', { params: { path: { id: 1 } } });
    expect(page.get('[data-test="name"]').text()).toBe('Stephen King');
    expect(page.get('[data-test="chip"]').text()).toBe('canonical');
    // A tinted chip, as MudBlazor's text chip, not bare text.
    expect(page.get('[data-test="chip"]').classes()).toContain('v-chip--variant-tonal');
    expect(page.find('[data-test="promote"]').exists()).toBe(false);
    expect(page.get('[data-test="aliases"]').text()).toBe('Including 1 alias: Richard Bachman');
  });

  it('shows an alias with a link to its canonical author and a promote button', async () => {
    const page = await mountPage(serve(bachmanDetail).client, '2');

    expect(page.get('[data-test="chip"]').text()).toBe('alias of Stephen King');
    expect(page.get('[data-test="canonical-link"]').attributes('href')).toBe('/app/authors/1');
    expect(page.get('[data-test="promote"]').text()).toBe('Promote to canonical');
    expect(page.find('[data-test="alias-select"]').exists()).toBe(false);
    expect(page.find('[data-test="aliases"]').exists()).toBe(false);
  });

  it('shows a warning when the author does not exist', async () => {
    const page = await mountPage(serve(null).client, '9');

    expect(page.get('[data-test="not-found"]').text()).toBe('No author found with id 9.');
    expect(page.find('[data-test="name"]').exists()).toBe(false);
  });

  it('renames through Save and reloads with the server message', async () => {
    const server = serve(kingDetail, answer(200, { message: 'Renamed to Steve.' }));
    const page = await mountPage(server.client);

    await page.get('[data-test="rename"]').trigger('click');
    await page.get('[data-test="rename-input"] input').setValue('Steve');
    await page.get('[data-test="rename-save"]').trigger('click');
    await flushPromises();

    expect(server.put).toHaveBeenCalledWith('/api/authors/{id}/name', { params: { path: { id: 1 } }, body: { name: 'Steve' } });
    expect(page.get('[data-test="notice"]').text()).toBe('Renamed to Steve.');
    expect(server.get).toHaveBeenCalledTimes(2);
    expect(page.find('[data-test="rename-input"]').exists()).toBe(false);
  });

  it('keeps the rename field open with the error when the server refuses the name', async () => {
    const server = serve(kingDetail, answer(409, { detail: 'Another author is already called Richard Bachman.' }));
    const page = await mountPage(server.client);

    await page.get('[data-test="rename"]').trigger('click');
    await page.get('[data-test="rename-input"] input').setValue('Richard Bachman');
    await page.get('[data-test="rename-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('Another author is already called Richard Bachman.');
    expect((page.get('[data-test="rename-input"] input').element as HTMLInputElement).value).toBe('Richard Bachman');
  });

  it('starts the rename with the current name and Cancel sends nothing', async () => {
    const server = serve(kingDetail);
    const page = await mountPage(server.client);

    await page.get('[data-test="rename"]').trigger('click');
    expect((page.get('[data-test="rename-input"] input').element as HTMLInputElement).value).toBe('Stephen King');
    await page.get('[data-test="rename-cancel"]').trigger('click');

    expect(server.put).not.toHaveBeenCalled();
    expect(page.find('[data-test="rename-input"]').exists()).toBe(false);
    expect(page.find('[data-test="rename"]').exists()).toBe(true);
  });

  it('promotes an alias and reloads', async () => {
    const server = serve(bachmanDetail, answer(200, { message: 'Richard Bachman is now canonical.' }));
    const page = await mountPage(server.client, '2');

    await page.get('[data-test="promote"]').trigger('click');
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/authors/{id}/promote', { params: { path: { id: 2 } } });
    expect(page.get('[data-test="notice"]').text()).toBe('Richard Bachman is now canonical.');
    expect(server.get).toHaveBeenCalledTimes(2);
  });

  it('marks a canonical author as an alias of a candidate', async () => {
    const server = serve(kingDetail, answer(200, { message: 'Linked.' }));
    const page = await mountPage(server.client);

    const select = page.getComponent(VSelect);
    expect(select.props('items')).toEqual(kingDetail.canonicalCandidates);
    select.vm.$emit('update:modelValue', 6);
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/authors/{id}/alias-of', {
      params: { path: { id: 1 } },
      body: { canonicalAuthorId: 6 },
    });
    expect(page.get('[data-test="notice"]').text()).toBe('Linked.');
    expect(server.get).toHaveBeenCalledTimes(2);
  });

  it('shows a refusal as the one error and no success message', async () => {
    const server = serve(bachmanDetail, answer(409, { detail: 'Stephen King is already an alias.' }));
    const page = await mountPage(server.client, '2');

    await page.get('[data-test="promote"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('Stephen King is already an alias.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect(server.get).toHaveBeenCalledTimes(2);
  });

  it('lists works with order, pen name, subtitle, dates, series and book links', async () => {
    const page = await mountPage(serve(kingDetail).client);

    expect(page.get('[data-test="works-toggle"]').text()).toBe('Works (2)');
    expect(page.get('[data-test="books-toggle"]').text()).toBe('Books (2)');
    const rows = page.findAll('[data-test="work"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.get('[data-test="work-published"]').text()).toBe('First published 1974');
    expect(rows[0]!.get('[data-test="work-books"] a').attributes('href')).toBe('/app/books/100');
    expect(rows[0]!.get('[data-test="work-books"]').text()).toBe('In:Carrie (Pocket)');
    expect(rows[1]!.get('[data-test="work-order"]').text()).toBe('#2');
    expect(rows[1]!.get('[data-test="work-as"]').text()).toBe('as Richard Bachman');
    expect(rows[1]!.get('[data-test="work-subtitle"]').text()).toBe('A curse');
    expect(rows[1]!.get('[data-test="work-series"]').text()).toBe('Collection: Dark Tower');
  });

  it('switches to the books view with covers, counts and links', async () => {
    const page = await mountPage(serve(kingDetail).client);

    await page.get('[data-test="books-toggle"]').trigger('click');

    expect(page.find('[data-test="work"]').exists()).toBe(false);
    const rows = page.findAll('[data-test="book"]');
    expect(rows.map((r) => r.attributes('href'))).toEqual(['/app/books/100', '/app/books/101']);
    expect(rows[0]!.get('[data-test="book-title"]').text()).toBe('Carrie (Pocket)');
    expect(rows[0]!.get('[data-test="book-counts"]').text()).toBe('2 editions · 1 copy');
    expect(rows[1]!.get('[data-test="book-counts"]').text()).toBe('1 edition · 3 copies');
    expect(rows[0]!.find('[data-test="cover"]').exists()).toBe(true);
    expect(rows[1]!.find('[data-test="cover"]').exists()).toBe(false);
  });

  it('reloads when the route id changes', async () => {
    const server = serve((id) => (id === 1 ? kingDetail : bachmanDetail));
    const page = await mountPage(server.client);
    expect(page.get('[data-test="name"]').text()).toBe('Stephen King');

    await page.setProps({ id: '2' });
    await flushPromises();

    expect(server.get).toHaveBeenLastCalledWith('/api/authors/{id}', { params: { path: { id: 2 } } });
    expect(page.get('[data-test="name"]').text()).toBe('Richard Bachman');
  });
});
