import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createRouter, createMemoryHistory } from 'vue-router';
import BookPairActions from './BookPairActions.vue';
import DuplicatesPage from './DuplicatesPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const book = (id: number, title: string, dateAdded: string) =>
  ({ id, title, authorName: null, editionCount: 0, copyCount: 0, dateAdded, editions: [] });
const lower = book(10, 'Dune', '2026-01-02T00:00:00Z');
const higher = book(11, 'Dune', '2026-01-03T00:00:00Z');

const outcomes = {
  descriptions: [
    { survivorId: 10, outcome: 'CapturedTwice', description: 'Delete 11 keep 10' },
    { survivorId: 11, outcome: 'CapturedTwice', description: 'Delete 10 keep 11' },
    { survivorId: 10, outcome: 'NotSameBook', description: 'Both stay' },
    { survivorId: 11, outcome: 'NotSameBook', description: 'Both stay too' },
  ],
};

function serve(resolve: unknown = answer(200, { success: true, errorMessage: null, message: 'Merged.', changed: true })) {
  const get = vi.fn().mockResolvedValue(answer(200, outcomes));
  const post = vi.fn().mockResolvedValue(resolve);
  return { get, post, client: { GET: get, POST: post } as unknown as ApiClient };
}

const mountActions = (client: ApiClient) =>
  mount(BookPairActions, { props: { lower, higher, client }, global: { plugins: [createBookcaseVuetify()] } });

const choose = async (wrapper: ReturnType<typeof mountActions>, outcome: string) => {
  await wrapper.get(`[data-test="outcome-${outcome}"]`).trigger('click');
  await flushPromises();
};

describe('BookPairActions', () => {
  it('says so when the outcome descriptions cannot be loaded, and asks again on the next choice', async () => {
    const server = serve();
    server.get.mockResolvedValueOnce(answer(500));
    const wrapper = mountActions(server.client);

    await choose(wrapper, 'CapturedTwice');
    expect(wrapper.get('[data-test="description"]').text()).toBe('Could not load what this outcome will do.');

    await choose(wrapper, 'NotSameBook');
    expect(server.get).toHaveBeenCalledTimes(2);
    expect(wrapper.get('[data-test="description"]').text()).toBe('Both stay');
  });

  it('shows the four outcome buttons', () => {
    const wrapper = mountActions(serve().client);

    expect(wrapper.findAll('[data-test^="outcome-"]').map((b) => b.text())).toEqual([
      'Captured twice by mistake', 'Same book, two copies', 'Different editions', 'Not the same book',
    ]);
    expect(wrapper.find('[data-test="confirm"]').exists()).toBe(false);
  });

  it('asks which book stays and describes the outcome', async () => {
    const server = serve();
    const wrapper = mountActions(server.client);

    await choose(wrapper, 'CapturedTwice');

    expect(server.get).toHaveBeenCalledWith('/api/duplicates/books/outcomes', { params: { query: { idA: 10, idB: 11 } } });
    const labels = wrapper.findAll('[data-test="survivor"]').map((r) => r.text());
    expect(labels).toEqual(['“Dune” (id 10, added 2 Jan 2026)', '“Dune” (id 11, added 3 Jan 2026)']);
    expect(wrapper.get('[data-test="description"]').text()).toBe('Delete 11 keep 10');
  });

  it('changes the description when the survivor changes', async () => {
    const wrapper = mountActions(serve().client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.findAll('[data-test="survivor"] input')[1]!.setValue(true);

    expect(wrapper.get('[data-test="description"]').text()).toBe('Delete 10 keep 11');
  });

  it('shows no survivor choice for not the same book', async () => {
    const wrapper = mountActions(serve().client);

    await choose(wrapper, 'NotSameBook');

    expect(wrapper.find('[data-test="survivors"]').exists()).toBe(false);
    expect(wrapper.get('[data-test="description"]').text()).toBe('Both stay');
  });

  it('posts the choice on confirm and reports the result', async () => {
    const server = serve();
    const wrapper = mountActions(server.client);
    await choose(wrapper, 'CapturedTwice');
    await wrapper.findAll('[data-test="survivor"] input')[1]!.setValue(true);

    await wrapper.get('[data-test="confirm-resolve"]').trigger('click');
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/duplicates/books/resolve', {
      body: { idA: 10, idB: 11, outcome: 'CapturedTwice', survivorId: 11 },
    });
    expect(wrapper.emitted('done')![0]).toEqual([{ message: 'Merged.', error: '', changed: true }]);
    expect(wrapper.find('[data-test="confirm"]').exists()).toBe(false);
  });

  it('sends the lower id as survivor for not the same book', async () => {
    const server = serve();
    const wrapper = mountActions(server.client);
    await choose(wrapper, 'NotSameBook');

    await wrapper.get('[data-test="confirm-resolve"]').trigger('click');
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/duplicates/books/resolve', {
      body: { idA: 10, idB: 11, outcome: 'NotSameBook', survivorId: 10 },
    });
  });

  it('reports a refusal as an error that may have changed something', async () => {
    const wrapper = mountActions(serve(answer(409, { detail: 'A copy is lent out.' })).client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.get('[data-test="confirm-resolve"]').trigger('click');
    await flushPromises();

    expect(wrapper.emitted('done')![0]).toEqual([{ message: '', error: 'A copy is lent out.', changed: true }]);
  });

  it('reports a bad request as an error that changed nothing', async () => {
    const wrapper = mountActions(serve(answer(400, { title: 'Bad request' })).client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.get('[data-test="confirm-resolve"]').trigger('click');
    await flushPromises();

    expect(wrapper.emitted('done')![0]![0]).toMatchObject({ message: '', changed: false });
  });

  it('closes on cancel without posting', async () => {
    const server = serve();
    const wrapper = mountActions(server.client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.get('[data-test="cancel"]').trigger('click');

    expect(wrapper.find('[data-test="confirm"]').exists()).toBe(false);
    expect(server.post).not.toHaveBeenCalled();
  });

  it('disables every button while the call is out', async () => {
    let finish: (value: unknown) => void = () => {};
    const server = serve();
    server.post.mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    const wrapper = mountActions(server.client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.get('[data-test="confirm-resolve"]').trigger('click');

    expect(wrapper.get('[data-test="outcome-CapturedTwice"]').attributes('disabled')).toBeDefined();
    expect(wrapper.get('[data-test="confirm-resolve"]').attributes('disabled')).toBeDefined();
    expect(wrapper.get('[data-test="cancel"]').attributes('disabled')).toBeDefined();
    finish(answer(200, { success: true, errorMessage: null, message: 'ok', changed: false }));
    await flushPromises();
    expect(wrapper.get('[data-test="outcome-CapturedTwice"]').attributes('disabled')).toBeUndefined();
  });

  it('resets when the pair changes', async () => {
    const wrapper = mountActions(serve().client);
    await choose(wrapper, 'CapturedTwice');

    await wrapper.setProps({ lower: book(20, 'Emma', '2026-02-01T00:00:00Z'), higher: book(21, 'Emma', '2026-02-02T00:00:00Z') });

    expect(wrapper.find('[data-test="confirm"]').exists()).toBe(false);
  });
});

describe('DuplicatesPage book pair resolve', () => {
  const report = { authors: [], works: [], editions: [], books: [{ lower, higher, dismissed: null, matchReason: 'Same title' }] };

  async function resolveOnPage(resolveAnswer: unknown) {
    const get = vi.fn().mockImplementation((path: string) =>
      Promise.resolve(path === '/api/duplicates' ? answer(200, report) : answer(200, outcomes)));
    const post = vi.fn().mockResolvedValue(resolveAnswer);
    const router = createRouter({ history: createMemoryHistory('/app/'), routes: [
      { path: '/duplicates', component: DuplicatesPage },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ] });
    await router.push('/duplicates');
    const page = mount(DuplicatesPage, {
      props: { client: { GET: get, POST: post } as unknown as ApiClient },
      global: { plugins: [router, createBookcaseVuetify()] },
    });
    await flushPromises();
    await page.findAll('[data-test="tab"]')[2]!.trigger('click');
    await page.get('[data-test="outcome-SameBookTwoCopies"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="confirm-resolve"]').trigger('click');
    await flushPromises();
    return { page, listLoads: get.mock.calls.filter(([path]) => path === '/api/duplicates').length };
  }

  it('reloads after a refusal and keeps the error on screen', async () => {
    const { page, listLoads } = await resolveOnPage(answer(409, { detail: 'An edition step was refused.' }));

    expect(page.get('[data-test="error"]').text()).toBe('An edition step was refused.');
    expect(listLoads).toBe(2);
  });

  it('shows the message and reloads when something changed', async () => {
    const { page, listLoads } = await resolveOnPage(
      answer(200, { success: true, errorMessage: null, message: 'Merged the two books.', changed: true }));

    expect(page.get('[data-test="notice"]').text()).toBe('Merged the two books.');
    expect(listLoads).toBe(2);
  });
});
