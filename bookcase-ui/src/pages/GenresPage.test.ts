import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { VAutocomplete } from 'vuetify/components';
import GenresPage from './GenresPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const genre = (id: number, name: string, parentGenreId: number | null, workCount: number, childCount = 0) => ({
  id,
  name,
  parentGenreId,
  workCount,
  childCount,
});

const genres = [
  genre(2, 'Sci-fi', 1, 3, 1),
  genre(1, 'Fiction', null, 1, 1),
  genre(3, 'Space opera', 2, 0),
  genre(4, 'Biography', null, 1),
];

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const done = (message = 'Done.') => vi.fn().mockResolvedValue(answer(200, { message }));

function serve(overrides: Partial<Record<'POST' | 'PUT' | 'DELETE', ReturnType<typeof vi.fn>>> = {}) {
  const GET = vi.fn().mockImplementation(() => Promise.resolve(answer(200, genres)));
  const methods = { POST: done(), PUT: done(), DELETE: done(), ...overrides };
  return { GET, ...methods, client: { GET, ...methods } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const page = mount(GenresPage, { props: { client }, global: { plugins: [createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

const rowOf = (page: VueWrapper, name: string) =>
  page.findAll('[data-test="genre-row"]').find((row) => row.text().startsWith(name))!;

describe('GenresPage', () => {
  it('draws the tree with work counts, sub-genres under their parent', async () => {
    const page = await mountPage(serve().client);

    const rows = page.findAll('[data-test="genre-row"]');

    expect(rows.map((row) => row.get('span').text())).toEqual(['Biography', 'Fiction', 'Sci-fi', 'Space opera']);
    expect(rows[0]!.get('[data-test="work-count"]').text()).toBe('1 work');
    expect(rows[2]!.get('[data-test="work-count"]').text()).toBe('3 works');
    expect(rows[3]!.attributes('style')).toContain('padding-left: 4.75rem');
  });

  it('adds a genre under a parent, shows the message, clears the name and reloads', async () => {
    const server = serve({ POST: done('Added "Noir".') });
    const page = await mountPage(server.client);

    await page.get('[data-test="new-name"] input').setValue('Noir');
    await page.get('[data-test="add"]').trigger('click');
    await flushPromises();

    expect(server.POST).toHaveBeenCalledWith('/api/genres', { body: { name: 'Noir', parentGenreId: null } });
    expect(page.get('[data-test="notice"]').text()).toContain('Added "Noir".');
    expect((page.get('[data-test="new-name"] input').element as HTMLInputElement).value).toBe('');
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('renames inline with Save and drops the edit with Cancel', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    await rowOf(page, 'Biography').get('[data-test="rename"]').trigger('click');
    await rowOf(page, 'Biography').get('[data-test="rename-cancel"]').trigger('click');
    expect(server.PUT).not.toHaveBeenCalled();

    await rowOf(page, 'Biography').get('[data-test="rename"]').trigger('click');
    await rowOf(page, 'Biography').get('[data-test="rename-name"] input').setValue('Memoir');
    await rowOf(page, 'Biography').get('[data-test="rename-save"]').trigger('click');
    await flushPromises();

    expect(server.PUT).toHaveBeenCalledWith('/api/genres/{id}/name', { params: { path: { id: 4 } }, body: { name: 'Memoir' } });
    expect(page.find('[data-test="rename-name"]').exists()).toBe(false);
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('offers no merge into itself or its sub-genres, and merges only after Confirm merge', async () => {
    const server = serve();
    const page = await mountPage(server.client);
    const sciFi = rowOf(page, 'Sci-fi');

    const offered = sciFi.findComponent(VAutocomplete).props('items') as { name: string }[];
    expect(offered.map((g) => g.name).sort()).toEqual(['Biography', 'Fiction']);

    sciFi.findComponent(VAutocomplete).vm.$emit('update:modelValue', genres[1]);
    await flushPromises();
    expect(server.POST).not.toHaveBeenCalled();
    expect(page.get('[data-test="merge-confirm"]').text()).toContain('Merge Sci-fi into Fiction — moves 3 works and 1 sub-genre and deletes Sci-fi. This can\'t be undone.');

    await page.get('[data-test="merge-go"]').trigger('click');
    await flushPromises();

    expect(server.POST).toHaveBeenCalledWith('/api/genres/{id}/merge', { params: { path: { id: 2 } }, body: { targetGenreId: 1 } });
    expect(page.find('[data-test="merge-confirm"]').exists()).toBe(false);
    expect(server.GET).toHaveBeenCalledTimes(2);
  });

  it('can cancel a pending merge', async () => {
    const server = serve();
    const page = await mountPage(server.client);

    rowOf(page, 'Biography').findComponent(VAutocomplete).vm.$emit('update:modelValue', genres[1]);
    await flushPromises();
    await page.get('[data-test="merge-cancel"]').trigger('click');

    expect(page.find('[data-test="merge-confirm"]').exists()).toBe(false);
    expect(server.POST).not.toHaveBeenCalled();
  });

  it('keeps the merge field wide enough for a name, so Delete wraps on a phone', async () => {
    const page = await mountPage(serve().client);

    expect(rowOf(page, 'Space opera').getComponent(VAutocomplete).classes()).toContain('bc-merge-into');
  });

  it('offers Delete only for a genre with no works and no sub-genres, and deletes it', async () => {
    const server = serve({ DELETE: done('Deleted "Space opera".') });
    const page = await mountPage(server.client);

    expect(page.findAll('[data-test="delete"]')).toHaveLength(1);
    expect(rowOf(page, 'Space opera').find('[data-test="delete"]').exists()).toBe(true);
    expect(rowOf(page, 'Sci-fi').find('[data-test="delete"]').exists()).toBe(false);

    await rowOf(page, 'Space opera').get('[data-test="delete"]').trigger('click');
    await flushPromises();

    expect(server.DELETE).toHaveBeenCalledWith('/api/genres/{id}', { params: { path: { id: 3 } } });
    expect(page.get('[data-test="notice"]').text()).toContain('Deleted "Space opera".');
  });

  it('shows a refusal, keeps the name typed and does not reload', async () => {
    const refused = vi.fn().mockResolvedValue(answer(409, { detail: 'A genre called "Noir" already exists.' }));
    const server = serve({ POST: refused });
    const page = await mountPage(server.client);

    await page.get('[data-test="new-name"] input').setValue('Noir');
    await page.get('[data-test="add"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('A genre called "Noir" already exists.');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect((page.get('[data-test="new-name"] input').element as HTMLInputElement).value).toBe('Noir');
    expect(server.GET).toHaveBeenCalledTimes(1);
  });

  it('says so when there are no genres', async () => {
    const GET = vi.fn().mockResolvedValue(answer(200, []));
    const page = await mountPage({ GET } as unknown as ApiClient);

    expect(page.get('[data-test="empty"]').text()).toBe('No genres yet. Add one above.');
  });
});
