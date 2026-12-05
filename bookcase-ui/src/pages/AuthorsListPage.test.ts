import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import AuthorsListPage from './AuthorsListPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function row(id: number, name: string, extra: Record<string, unknown> = {}) {
  return {
    id, name, canonicalAuthorId: null, canonicalName: null, aliasNames: [],
    workCount: 2, bookCount: 1, seriesCount: 0, isUnused: false, ...extra,
  };
}

const king = row(1, 'Stephen King', { aliasNames: ['Richard Bachman'], workCount: 1 });
const bachman = row(2, 'Richard Bachman', { canonicalAuthorId: 1, canonicalName: 'Stephen King' });
const unusedA = row(3, 'Unused A', { isUnused: true, workCount: 0, bookCount: 0 });
const unusedB = row(4, 'Unused B', { isUnused: true, workCount: 0, bookCount: 0 });

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

// A stand-in server: `authors` is what the list answers; `del` answers each delete.
function serve(authors: unknown[], del = vi.fn().mockResolvedValue(answer(200, { message: 'Deleted it.' }))) {
  const get = vi.fn().mockImplementation(() => Promise.resolve(answer(200, authors)));
  return { get, del, client: { GET: get, DELETE: del } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/authors', name: 'authors', component: AuthorsListPage },
      { path: '/add', name: 'add', component: { render: () => null } },
      { path: '/authors/:id', name: 'author-detail', component: { render: () => null } },
    ],
  });
  await router.push('/authors');
  const inlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };
  const page = mount(AuthorsListPage, {
    props: { client },
    global: { plugins: [router, createBookcaseVuetify()], stubs: { VDialog: inlineDialog } },
  });
  await flushPromises();
  return page;
}

type Page = Awaited<ReturnType<typeof mountPage>>;

async function unusedOn(page: Page) {
  await page.get('[data-test="unused-only"] input').setValue(true);
}

describe('AuthorsListPage', () => {
  it('lists each author with a chip, counts and a link to the author page', async () => {
    const page = await mountPage(serve([king, bachman, unusedA]).client);

    const rows = page.findAll('[data-test="row"]');
    expect(rows.map((r) => r.get('[data-test="name"]').text())).toEqual(['Stephen King', 'Richard Bachman', 'Unused A']);
    expect(rows.map((r) => r.get('[data-test="chip"]').text())).toEqual(['canonical', 'alias of Stephen King', 'canonical']);
    expect(rows[0]!.get('[data-test="works"]').text()).toBe('1 work');
    expect(rows[1]!.get('[data-test="works"]').text()).toBe('2 works');
    expect(rows[0]!.get('[data-test="series"]').text()).toBe('0 series');
    expect(rows[0]!.get('[data-test="name"]').attributes('href')).toBe('/app/authors/1');
    expect(rows.map((r) => r.find('[data-test="delete"]').exists())).toEqual([false, false, true]);
  });

  it('filters by an alias name and hides alias rows with the switch', async () => {
    const page = await mountPage(serve([king, bachman, unusedA]).client);

    await page.get('[data-test="show-aliases"] input').setValue(false);
    expect(page.findAll('[data-test="name"]').map((n) => n.text())).toEqual(['Stephen King', 'Unused A']);

    await page.get('[data-test="search"] input').setValue('bachman');
    expect(page.findAll('[data-test="name"]').map((n) => n.text())).toEqual(['Stephen King']);

    await page.get('[data-test="search"] input').setValue('zzz');
    expect(page.get('[data-test="no-match"]').text()).toBe('No authors match the current filter.');
  });

  it('shows the empty state with a link to add a book', async () => {
    const page = await mountPage(serve([]).client);

    expect(page.get('[data-test="empty"]').text()).toContain('No authors yet');
    expect(page.get('[data-test="empty"] a').attributes('href')).toBe('/app/add');
  });

  it('deletes an unused author after a confirm and shows the server message', async () => {
    const server = serve([king, unusedA]);
    const page = await mountPage(server.client);

    await page.get('[data-test="delete"]').trigger('click');
    expect(page.get('[data-test="confirm"]').text()).toContain('"Unused A" is not credited');
    expect(server.del).not.toHaveBeenCalled();
    await page.get('[data-test="confirm-yes"]').trigger('click');
    await flushPromises();

    expect(server.del).toHaveBeenCalledWith('/api/authors/{id}', { params: { path: { id: 3 } } });
    expect(page.get('[data-test="notice"]').text()).toBe('Deleted it.');
    expect(page.find('[data-test="error"]').exists()).toBe(false);
    expect(server.get).toHaveBeenCalledTimes(2);
  });

  it('does nothing when the confirm is cancelled', async () => {
    const server = serve([unusedA]);
    const page = await mountPage(server.client);

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="confirm-cancel"]').trigger('click');

    expect(server.del).not.toHaveBeenCalled();
    expect(page.find('[data-test="confirm"]').exists()).toBe(false);
  });

  it('shows the refusal when a delete is refused', async () => {
    const server = serve([unusedA], vi.fn().mockResolvedValue(answer(409, { detail: 'Unused A now has a work.' })));
    const page = await mountPage(server.client);

    await page.get('[data-test="delete"]').trigger('click');
    await page.get('[data-test="confirm-yes"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('Unused A now has a work.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
  });

  it('deletes all shown unused rows, counting the deleted and joining refusals', async () => {
    const del = vi.fn()
      .mockResolvedValueOnce(answer(200, { message: 'Deleted Unused A.' }))
      .mockResolvedValueOnce(answer(409, { detail: 'Unused B has a work.' }));
    const server = serve([king, unusedA, unusedB], del);
    const page = await mountPage(server.client);

    expect(page.find('[data-test="delete-all"]').exists()).toBe(false);
    await unusedOn(page);
    expect(page.get('[data-test="delete-all"]').text()).toBe('Delete all shown (2)');
    await page.get('[data-test="delete-all"]').trigger('click');
    expect(page.get('[data-test="confirm"]').text()).toContain('Delete 2 unused authors?');
    await page.get('[data-test="confirm-yes"]').trigger('click');
    await flushPromises();

    expect(del.mock.calls.map(([, init]) => init.params.path.id)).toEqual([3, 4]);
    expect(page.get('[data-test="notice"]').text()).toBe('Deleted 1 unused author.');
    expect(page.get('[data-test="error"]').text()).toBe('Unused B has a work.');
    expect(server.get).toHaveBeenCalledTimes(2);
  });
});
