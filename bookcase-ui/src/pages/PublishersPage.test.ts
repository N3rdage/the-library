import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import { VAutocomplete } from 'vuetify/components';
import PublishersPage from './PublishersPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const publishers = [
  { id: 1, name: 'Tor', editionCount: 2 },
  { id: 2, name: 'Tor Books', editionCount: 1 },
  { id: 3, name: 'Unused House', editionCount: 0 },
];

const editionsOf = (id: number) => ({
  editions:
    id === 1
      ? [
          { id: 10, bookId: 100, bookTitle: 'Dune', isbn: '9780441013593', format: 'Hardcover', datePrinted: '1990-05-01', coverUrl: 'https://covers.example/dune.jpg', copyCount: 2 },
          { id: 11, bookId: 101, bookTitle: 'Emma', isbn: null, format: 'TradePaperback', datePrinted: null, coverUrl: null, copyCount: 1 },
        ]
      : [],
});

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const done = (message = 'Done.') => vi.fn().mockResolvedValue(answer(200, { message }));

function serve(overrides: Partial<Record<'POST' | 'PUT' | 'DELETE', ReturnType<typeof vi.fn>>> = {}) {
  const GET = vi.fn().mockImplementation((path: string, options?: { params: { path: { id: number } } }) =>
    Promise.resolve(path === '/api/publishers' ? answer(200, publishers) : answer(200, editionsOf(options!.params.path.id))),
  );
  const methods = { POST: done(), PUT: done(), DELETE: done(), ...overrides };
  return { GET, ...methods, client: { GET, ...methods } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/publishers', name: 'publishers', component: PublishersPage },
      { path: '/add', name: 'add', component: { render: () => null } },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/publishers');
  const page = mount(PublishersPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

const rowOf = (page: VueWrapper, name: string) =>
  page.findAll('[data-test="publisher-row"]').find((row) => row.text().startsWith(name) && row.get('span').text() === name)!;

describe('PublishersPage', () => {
  it('shows the help text and each publisher with its edition count', async () => {
    const page = await mountPage(serve().client);

    expect(page.get('[data-test="help"]').text()).toContain('Every publisher that currently attaches to an edition.');
    expect(page.findAll('[data-test="publisher-row"]').map((row) => row.get('span').text())).toEqual(['Tor', 'Tor Books', 'Unused House']);
    expect(page.findAll('[data-test="edition-count"]').map((count) => count.text())).toEqual(['2 editions', '1 edition', '0 editions']);
  });

  it('says so, with a link to the Add page, when there are no publishers', async () => {
    const GET = vi.fn().mockResolvedValue(answer(200, []));
    const page = await mountPage({ GET } as unknown as ApiClient);

    expect(page.get('[data-test="empty"]').text()).toContain('No publishers yet — add a book with a publisher to seed the list.');
    expect(page.get('[data-test="add-book"]').attributes('href')).toBe('/app/add');
  });

  it('loads a publisher\'s editions on first expand only, each linking to its book', async () => {
    const server = serve();
    const page = await mountPage(server.client);
    expect(server.GET).toHaveBeenCalledTimes(1);

    await rowOf(page, 'Tor').get('[data-test="publisher-header"]').trigger('click');
    await flushPromises();

    expect(server.GET).toHaveBeenLastCalledWith('/api/publishers/{id}/editions', { params: { path: { id: 1 } } });
    const editions = rowOf(page, 'Tor').findAll('[data-test="edition"]');
    expect(editions.map((edition) => edition.attributes('href'))).toEqual(['/app/books/100', '/app/books/101']);
    expect(editions[0]!.text()).toContain('Dune');
    expect(editions[0]!.text()).toContain('Hardcover');
    expect(editions[0]!.text()).toContain('1990');
    expect(editions[0]!.text()).toContain('ISBN 9780441013593');
    expect(editions[0]!.text()).toContain('2 copies');
    expect(editions[0]!.get('img').attributes('src')).toBe('https://covers.example/dune.jpg');
    expect(editions[1]!.text()).toContain('Trade Paperback');
    expect(editions[1]!.text()).toContain('1 copy');
    expect(editions[1]!.find('img').exists()).toBe(false);

    await rowOf(page, 'Tor').get('[data-test="publisher-header"]').trigger('click');
    expect(rowOf(page, 'Tor').find('[data-test="editions"]').exists()).toBe(false);
    await rowOf(page, 'Tor').get('[data-test="publisher-header"]').trigger('click');
    expect(rowOf(page, 'Tor').findAll('[data-test="edition"]')).toHaveLength(2);
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('says when no edition references an expanded publisher', async () => {
    const page = await mountPage(serve().client);

    await rowOf(page, 'Unused House').get('[data-test="publisher-header"]').trigger('click');
    await flushPromises();

    expect(rowOf(page, 'Unused House').get('[data-test="no-editions"]').text()).toBe('No editions reference this publisher.');
  });

  it('renames inline with Save and drops the edit with Cancel', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    await rowOf(page, 'Tor Books').get('[data-test="rename"]').trigger('click');
    await rowOf(page, 'Tor Books').get('[data-test="rename-cancel"]').trigger('click');
    expect(server.PUT).not.toHaveBeenCalled();

    await rowOf(page, 'Tor Books').get('[data-test="rename"]').trigger('click');
    await rowOf(page, 'Tor Books').get('[data-test="rename-name"] input').setValue('Tor Books UK');
    await rowOf(page, 'Tor Books').get('[data-test="rename-save"]').trigger('click');
    await flushPromises();

    expect(server.PUT).toHaveBeenCalledWith('/api/publishers/{id}/name', { params: { path: { id: 2 } }, body: { name: 'Tor Books UK' } });
    expect(page.find('[data-test="rename-name"]').exists()).toBe(false);
    expect(page.get('[data-test="notice"]').text()).toBe('Done.');
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('offers no merge into itself, and merges only after Confirm merge', async () => {
    const server = serve();
    const page = await mountPage(server.client);
    const tor = rowOf(page, 'Tor');

    const offered = tor.findComponent(VAutocomplete).props('items') as { name: string }[];
    expect(offered.map((p) => p.name)).toEqual(['Tor Books', 'Unused House']);

    tor.findComponent(VAutocomplete).vm.$emit('update:modelValue', publishers[1]);
    await flushPromises();
    expect(server.POST).not.toHaveBeenCalled();
    expect(page.get('[data-test="merge-confirm"]').text()).toContain('Merge Tor into Tor Books — reassigns 2 editions and deletes Tor. This can\'t be undone.');

    await page.get('[data-test="merge-go"]').trigger('click');
    await flushPromises();

    expect(server.POST).toHaveBeenCalledWith('/api/publishers/{id}/merge', { params: { path: { id: 1 } }, body: { targetPublisherId: 2 } });
    expect(page.find('[data-test="merge-confirm"]').exists()).toBe(false);
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('can cancel a pending merge', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    rowOf(page, 'Tor').findComponent(VAutocomplete).vm.$emit('update:modelValue', publishers[1]);
    await flushPromises();
    await page.get('[data-test="merge-cancel"]').trigger('click');

    expect(page.find('[data-test="merge-confirm"]').exists()).toBe(false);
    expect(server.POST).not.toHaveBeenCalled();
  });

  it('offers Delete only for an unused publisher, and deletes it', async () => {
    const server = serve({ DELETE: done('Deleted "Unused House".') });
    const page = await mountPage(server.client);

    expect(page.findAll('[data-test="delete"]')).toHaveLength(1);
    expect(rowOf(page, 'Tor').find('[data-test="delete"]').exists()).toBe(false);

    await rowOf(page, 'Unused House').get('[data-test="delete"]').trigger('click');
    await flushPromises();

    expect(server.DELETE).toHaveBeenCalledWith('/api/publishers/{id}', { params: { path: { id: 3 } } });
    expect(page.get('[data-test="notice"]').text()).toContain('Deleted "Unused House".');
  });

  it('shows a refusal and does not reload', async () => {
    const refused = vi.fn().mockResolvedValue(answer(409, { detail: 'A publisher called "Tor Books" already exists.' }));
    const server = serve({ PUT: refused });
    const page = await mountPage(server.client);

    await rowOf(page, 'Tor').get('[data-test="rename"]').trigger('click');
    await rowOf(page, 'Tor').get('[data-test="rename-name"] input').setValue('Tor Books');
    await rowOf(page, 'Tor').get('[data-test="rename-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('A publisher called "Tor Books" already exists.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect(server.GET).toHaveBeenCalledTimes(1);
  });

  it('says so when the list cannot be loaded', async () => {
    const GET = vi.fn().mockResolvedValue(answer(500, {}));
    const page = await mountPage({ GET } as unknown as ApiClient);

    expect(page.get('[data-test="error"]').text()).toBe('Could not load the publishers. The server answered 500.');
  });
});
