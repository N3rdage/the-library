import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import WishlistGapsCard from './WishlistGapsCard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const foundation = {
  seriesId: 3,
  seriesName: 'Foundation',
  author: 'Isaac Asimov',
  ownedCount: 2,
  expectedCount: 5,
  missingPositions: [2, 4, 5],
  ownedBooks: [
    { id: 9, title: 'Foundation', seriesOrderLabel: '1' },
    { id: 10, title: 'Second Foundation', seriesOrderLabel: null },
  ],
};
const discworld = {
  seriesId: 4,
  seriesName: 'Discworld',
  author: null,
  ownedCount: 3,
  highestOwnedOrder: 5,
  ownedOrders: [1, 5, 7],
};

function ok(data?: unknown) {
  return Promise.resolve({ data, response: new Response(null, { status: 200 }) });
}

type Mock = ReturnType<typeof vi.fn>;

async function mountCard(result: unknown, post: Mock = vi.fn(() => ok({ added: 0 }))) {
  const get = vi.fn(() => ok(result));
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/', component: { render: () => null } },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
      { path: '/series/:id', component: { render: () => null } },
    ],
  });
  await router.push('/');
  const card = mount(WishlistGapsCard, {
    props: { client: { GET: get, POST: post } as unknown as ApiClient },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { card, get, post };
}

function postedSlots(post: { mock: { calls: unknown[][] } }, call: number) {
  return ((post.mock.calls[call]?.[1] as { body: { slots: number[] } }).body.slots);
}

async function check(card: ReturnType<typeof mount>) {
  await card.get('[data-test="check-gaps"]').trigger('click');
  await flushPromises();
}

describe('WishlistGapsCard', () => {
  it('waits for Check gaps, then shows each gap with its series link, author and count', async () => {
    const { card, get } = await mountCard({ gaps: [foundation], openSeries: [] });
    expect(get).not.toHaveBeenCalled();
    expect(card.find('[data-test="gaps-hint"]').exists()).toBe(true);
    await check(card);
    expect(get).toHaveBeenCalledWith('/api/wishlist/gaps');
    expect(card.find('[data-test="check-gaps"]').exists()).toBe(false);
    expect(card.get('[data-test="gap-series"]').attributes('href')).toBe('/app/series/3');
    expect(card.get('[data-test="gap-author"]').text()).toBe('by Isaac Asimov');
    expect(card.get('[data-test="gap-count"]').text()).toBe('2 / 5');
    expect(card.findAll('[data-test="slot"]').map((s) => s.text())).toEqual(['#2', '#4', '#5']);
    expect(card.get('[data-test="owned-summary"]').text()).toBe('You have 2 books');
    const books = card.findAll('[data-test="owned-book"]');
    expect(books[0]?.text()).toMatch(/^#1\s*Foundation$/);
    expect(books[0]?.get('a').attributes('href')).toBe('/app/books/9');
    expect(books[1]?.text()).toBe('Second Foundation');
  });

  it('says so when there are no gaps', async () => {
    const { card } = await mountCard({ gaps: [], openSeries: [] });
    await check(card);
    expect(card.get('[data-test="gaps-empty"]').text())
      .toBe('No gaps found — all your numbered series are complete!');
    expect(card.find('[data-test="open-card"]').exists()).toBe(false);
  });

  it('toggles pills, selects all and clears', async () => {
    const { card } = await mountCard({ gaps: [foundation], openSeries: [] });
    await check(card);
    expect(card.find('[data-test="add-selected"]').exists()).toBe(false);
    await card.findAll('[data-test="slot"]')[1]?.trigger('click');
    expect(card.get('[data-test="add-selected"]').text()).toBe('Add 1 to wishlist');
    expect(card.find('[data-test="select-all"]').exists()).toBe(false);
    await card.findAll('[data-test="slot"]')[1]?.trigger('click');
    expect(card.find('[data-test="add-selected"]').exists()).toBe(false);
    await card.get('[data-test="select-all"]').trigger('click');
    expect(card.get('[data-test="add-selected"]').text()).toBe('Add 3 to wishlist');
    await card.get('[data-test="clear-selected"]').trigger('click');
    expect(card.find('[data-test="add-selected"]').exists()).toBe(false);
    expect(card.find('[data-test="select-all"]').exists()).toBe(true);
  });

  it('posts the selected slots in order and reports the count added', async () => {
    const post = vi.fn(() => ok({ added: 2 }));
    const { card } = await mountCard({ gaps: [foundation], openSeries: [] }, post);
    await check(card);
    const slots = card.findAll('[data-test="slot"]');
    await slots[2]?.trigger('click');
    await slots[0]?.trigger('click');
    await card.get('[data-test="add-selected"]').trigger('click');
    await flushPromises();
    expect(post).toHaveBeenCalledWith('/api/wishlist/series/{seriesId}/slots', {
      params: { path: { seriesId: 3 } },
      body: { slots: [2, 5] },
    });
    expect(card.emitted('added')).toEqual([['Added 2 stubs to your wishlist.']]);
    expect(card.find('[data-test="add-selected"]').exists()).toBe(false);
  });

  it('reports one stub, and slots that were already there', async () => {
    const post = vi.fn()
      .mockReturnValueOnce(ok({ added: 1 }))
      .mockReturnValueOnce(ok({ added: 0 }));
    const { card } = await mountCard({ gaps: [foundation], openSeries: [] }, post);
    await check(card);
    for (let i = 0; i < 2; i++) {
      await card.get('[data-test="select-all"]').trigger('click');
      await card.get('[data-test="add-selected"]').trigger('click');
      await flushPromises();
    }
    expect(card.emitted('added')).toEqual([
      ['Added 1 stub to your wishlist.'],
      ['Selected slots were already on your wishlist — nothing new added.'],
    ]);
  });

  it('reports a refused add and keeps the selection', async () => {
    const post = vi.fn(() => Promise.resolve({
      data: undefined,
      error: { errors: { slots: ['Pick at least one slot.'] } },
      response: new Response(null, { status: 400 }),
    }));
    const { card } = await mountCard({ gaps: [foundation], openSeries: [] }, post);
    await check(card);
    await card.get('[data-test="select-all"]').trigger('click');
    await card.get('[data-test="add-selected"]').trigger('click');
    await flushPromises();
    expect(card.emitted('failed')).toEqual([['Pick at least one slot.']]);
    expect(card.emitted('added')).toBeUndefined();
    expect(card.find('[data-test="add-selected"]').exists()).toBe(true);
  });

  it('shows the open-ended card only after a check, with counts', async () => {
    const { card } = await mountCard({ gaps: [], openSeries: [discworld] });
    expect(card.find('[data-test="open-card"]').exists()).toBe(false);
    await check(card);
    expect(card.get('[data-test="open-owned"]').text()).toBe('— you own 3');
    expect(card.get('[data-test="open-highest"]').text()).toBe('(highest #5)');
    expect(card.get('[data-test="open-count"] input').element).toHaveProperty('value', '10');
    expect(card.get('[data-test="open-series"]').text()).toContain('starting from #6');
  });

  it('adds the next N slots after the highest, skipping owned ones', async () => {
    const post = vi.fn(() => ok({ added: 3 }));
    const { card } = await mountCard({ gaps: [], openSeries: [{ ...discworld, ownedOrders: [1, 5, 7, 9] }] }, post);
    await check(card);
    await card.get('[data-test="open-count"] input').setValue('4');
    await card.get('[data-test="open-add"]').trigger('click');
    await flushPromises();
    expect(post).toHaveBeenCalledWith('/api/wishlist/series/{seriesId}/slots', {
      params: { path: { seriesId: 4 } },
      body: { slots: [6, 8, 10, 11] },
    });
    expect(card.emitted('added')).toEqual([['Added 3 stubs from Discworld to your wishlist.']]);
  });

  it('defaults to ten slots, clamps to 1-100 and reports nothing new', async () => {
    const post = vi.fn(() => ok({ added: 0 }));
    const { card } = await mountCard({ gaps: [], openSeries: [{ ...discworld, highestOwnedOrder: 0, ownedOrders: [] }] }, post);
    await check(card);
    await card.get('[data-test="open-add"]').trigger('click');
    await flushPromises();
    expect(postedSlots(post, 0)).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
    expect(card.emitted('added')?.[0]).toEqual(['All 10 slots were already on your wishlist — nothing new added.']);

    await card.get('[data-test="open-count"] input').setValue('500');
    await card.get('[data-test="open-add"]').trigger('click');
    await flushPromises();
    expect(postedSlots(post, 1)).toHaveLength(100);

    await card.get('[data-test="open-count"] input').setValue('0');
    await card.get('[data-test="open-add"]').trigger('click');
    await flushPromises();
    expect(postedSlots(post, 2)).toEqual([1]);
  });

  it('shows a failure when the check cannot reach the server', async () => {
    const router = createRouter({ history: createMemoryHistory('/app/'), routes: [{ path: '/', component: { render: () => null } }] });
    await router.push('/');
    const card = mount(WishlistGapsCard, {
      props: { client: { GET: vi.fn(() => Promise.reject(new Error('offline'))) } as unknown as ApiClient },
      global: { plugins: [router, createBookcaseVuetify()] },
    });
    await check(card);
    expect(card.get('[data-test="gaps-failure"]').text()).toContain('Check your connection');
    expect(card.find('[data-test="check-gaps"]').exists()).toBe(true);
  });
});
