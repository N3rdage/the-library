import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AssistantGenreCleanupCard from './AssistantGenreCleanupCard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const rows = [
  { id: 1, title: 'Dune', subtitle: null, author: 'Frank Herbert', currentGenres: ['Fiction'] },
  { id: 2, title: 'Ubik', subtitle: null, author: 'Philip K. Dick', currentGenres: [] },
];
const suggested = { suggestedGenres: ['Fiction', 'Science Fiction'], reasoning: 'Desert epic.' };

function serve(books: unknown[] = rows, post: (path: string) => unknown = (path) => (path.endsWith('/genres')
  ? answer(200, { genres: ['Fiction', 'Science Fiction'] })
  : answer(200, suggested))) {
  const GET = vi.fn(() => Promise.resolve(answer(200, { books })));
  const POST = vi.fn((path: string) => Promise.resolve(post(path)));
  return { GET, POST, client: { GET, POST } as unknown as ApiClient };
}

async function mountCard(client: ApiClient) {
  const card = mount(AssistantGenreCleanupCard, {
    props: { client, provider: 'Anthropic' },
    global: { plugins: [createBookcaseVuetify()] },
  });
  await card.get('[data-test="load-books"]').trigger('click');
  await flushPromises();
  return card;
}

type Card = Awaited<ReturnType<typeof mountCard>>;

async function suggest(card: Card, index = 0) {
  await card.findAll('[data-test="suggest-genres"]')[index]!.trigger('click');
  await flushPromises();
}

describe('AssistantGenreCleanupCard', () => {
  it('lists the books with their genres or a No genres badge', async () => {
    const card = await mountCard(serve().client);

    const books = card.findAll('[data-test="genre-book"]');
    expect(books).toHaveLength(2);
    expect(books[0]!.text()).toContain('Frank Herbert');
    expect(books[0]!.get('[data-test="current-genre"]').text()).toBe('Fiction');
    expect(books[1]!.get('[data-test="no-genres"]').text()).toBe('No genres');
    expect(card.find('[data-test="load-books"]').exists()).toBe(false);
    // A divider between rows, as Blazor, and none above the first.
    expect(card.findAll('[data-test="genre-divider"]')).toHaveLength(1);
  });

  it('says so when every book has genres', async () => {
    const card = await mountCard(serve([]).client);

    expect(card.get('[data-test="all-genred"]').text()).toBe('All books have genres assigned.');
  });

  it('suggests genres with the provider, marks the new ones and emits used', async () => {
    const { client, POST } = serve();
    const card = await mountCard(client);

    await suggest(card);

    expect(POST).toHaveBeenCalledWith('/api/ai/genre-cleanup/{bookId}/suggestion', { params: { path: { bookId: 1 }, query: { provider: 'Anthropic' } } });
    expect(card.get('[data-test="new-genre"]').text()).toBe('Science Fiction (new)');
    expect(card.get('[data-test="known-genre"]').text()).toBe('Fiction');
    expect(card.get('[data-test="genre-reasoning"]').text()).toBe('Desert epic.');
    expect(card.get('[data-test="accept-new"]').text()).toBe('Accept 1 new');
    expect(card.emitted('used')).toEqual([[true]]);
  });

  it('allows one suggestion request at a time', async () => {
    let release: (value: unknown) => void = () => undefined;
    const { client } = serve(rows, () => new Promise((resolve) => { release = resolve; }));
    const card = await mountCard(client);

    await card.findAll('[data-test="suggest-genres"]')[0]!.trigger('click');

    expect(card.findAll('[data-test="suggest-genres"]').every((b) => b.attributes('disabled') !== undefined)).toBe(true);
    release(answer(200, suggested));
    await flushPromises();
    expect(card.findAll('[data-test="suggest-genres"]').every((b) => b.attributes('disabled') === undefined)).toBe(true);
  });

  it('accepts only the new genres and updates the chips', async () => {
    const { client, POST } = serve(rows, (path) => (path.endsWith('/genres') ? answer(200, { genres: ['Fiction', 'Science Fiction'] }) : answer(200, suggested)));
    const card = await mountCard(client);
    await suggest(card);

    await card.get('[data-test="accept-new"]').trigger('click');
    await flushPromises();

    expect(POST).toHaveBeenLastCalledWith('/api/ai/genre-cleanup/{bookId}/genres', { params: { path: { bookId: 1 } }, body: { genres: ['Science Fiction'] } });
    const chips = card.findAll('[data-test="genre-book"]')[0]!.findAll('[data-test="current-genre"]');
    expect(chips.map((c) => c.text())).toEqual(['Fiction', 'Science Fiction']);
    expect(card.find('[data-test="genre-suggestion"]').exists()).toBe(false);
  });

  it('accepts all the suggested genres', async () => {
    const { client, POST } = serve();
    const card = await mountCard(client);
    await suggest(card, 1);

    await card.get('[data-test="accept-all"]').trigger('click');
    await flushPromises();

    expect(POST).toHaveBeenLastCalledWith('/api/ai/genre-cleanup/{bookId}/genres', { params: { path: { bookId: 2 } }, body: { genres: ['Fiction', 'Science Fiction'] } });
    expect(card.findAll('[data-test="genre-book"]')[1]!.find('[data-test="no-genres"]').exists()).toBe(false);
  });

  it('offers only Dismiss when nothing is new, and dismisses', async () => {
    const card = await mountCard(serve(rows, () => answer(200, { suggestedGenres: ['Fiction'], reasoning: '' })).client);
    await suggest(card);

    expect(card.find('[data-test="accept-new"]').exists()).toBe(false);
    expect(card.find('[data-test="genre-reasoning"]').exists()).toBe(false);
    await card.get('[data-test="dismiss-genres"]').trigger('click');

    expect(card.find('[data-test="genre-suggestion"]').exists()).toBe(false);
  });

  it('shows a failure on that book and still emits used', async () => {
    const card = await mountCard(serve(rows, () => answer(502, { detail: 'Upstream down.' })).client);

    await suggest(card, 1);

    const books = card.findAll('[data-test="genre-book"]');
    expect(books[1]!.get('[data-test="genre-error"]').text()).toBe('AI request failed: Upstream down.');
    expect(books[0]!.find('[data-test="genre-error"]').exists()).toBe(false);
    expect(card.emitted('used')).toEqual([[false]]);
  });

  it('shows the validation message when the genres are refused', async () => {
    const refusal = { title: 'One or more validation errors occurred.', errors: { genres: ['Name at least one genre.'] } };
    const card = await mountCard(serve(rows, (path) => (path.endsWith('/genres') ? answer(400, refusal) : answer(200, suggested))).client);
    await suggest(card);

    await card.get('[data-test="accept-all"]').trigger('click');
    await flushPromises();

    expect(card.get('[data-test="genre-error"]').text()).toBe('Could not add the genres: Name at least one genre.');
  });

  it.each([
    ['an error response', () => Promise.resolve(answer(500, { detail: 'Database down.' })), 'Database down.'],
    ['a thrown request', () => Promise.reject(new Error('offline')), 'offline'],
  ])('shows %s when loading the books fails', async (_name, fail, reason) => {
    const GET = vi.fn(fail);
    const client = { GET, POST: vi.fn() } as unknown as ApiClient;
    const card = mount(AssistantGenreCleanupCard, { props: { client, provider: null }, global: { plugins: [createBookcaseVuetify()] } });

    await card.get('[data-test="load-books"]').trigger('click');
    await flushPromises();

    expect(card.get('[data-test="load-error"]').text()).toBe(`Could not load the books: ${reason}`);
    expect(card.find('[data-test="load-books"]').exists()).toBe(true);
  });

  it('keeps the suggestion and shows the error when accepting fails', async () => {
    const card = await mountCard(serve(rows, (path) => (path.endsWith('/genres') ? answer(404, { detail: 'That book was not found.' }) : answer(200, suggested))).client);
    await suggest(card);

    await card.get('[data-test="accept-all"]').trigger('click');
    await flushPromises();

    expect(card.get('[data-test="genre-error"]').text()).toBe('Could not add the genres: That book was not found.');
    expect(card.find('[data-test="genre-suggestion"]').exists()).toBe(true);
  });
});
