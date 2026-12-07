import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import WishlistPage from './WishlistPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const dune = {
  id: 3,
  title: 'Dune',
  author: 'Frank Herbert',
  priority: 'Medium',
  isbn: '9780441172719',
  coverUrl: 'https://covers.example/dune.jpg',
  seriesName: 'Dune Chronicles',
  seriesOrder: 1,
};
const emma = {
  id: 4,
  title: 'Emma',
  author: 'Jane Austen',
  priority: 'High',
  isbn: null,
  coverUrl: null,
  seriesName: null,
  seriesOrder: null,
};

function ok(data?: unknown, status = 200) {
  return Promise.resolve({ data, response: new Response(null, { status }) });
}

function refused(status: number, error?: unknown) {
  return Promise.resolve({ data: undefined, error, response: new Response(null, { status }) });
}

async function mountPage(client: Partial<Record<'GET' | 'POST' | 'DELETE', ReturnType<typeof vi.fn>>>, query = '') {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/wishlist', name: 'wishlist', component: WishlistPage },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push(`/wishlist${query}`);
  const page = mount(WishlistPage, {
    props: { client: client as unknown as ApiClient },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { page, router };
}

function titles(page: VueWrapper) {
  return page.findAll('[data-test="row"] [data-test="title"]').map((t) => t.text());
}

async function openQuickAdd(page: VueWrapper) {
  await page.get('[data-test="toggle-quick-add"]').trigger('click');
}

async function fill(page: VueWrapper, test: string, value: string) {
  await page.get(`[data-test="${test}"] input`).setValue(value);
}

describe('WishlistPage', () => {
  it('shows a loading indicator, then the rows with their chips', async () => {
    let finish: (value: unknown) => void = () => {};
    const get = vi.fn(() => new Promise((resolve) => { finish = resolve; }));
    const { page } = await mountPage({ GET: get });
    expect(page.find('[data-test="loading"]').exists()).toBe(true);
    finish({ data: [emma, dune], response: new Response(null, { status: 200 }) });
    await flushPromises();
    expect(page.find('[data-test="loading"]').exists()).toBe(false);
    const rows = page.findAll('[data-test="row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]?.get('[data-test="priority"]').text()).toBe('High');
    expect(rows[0]?.get('[data-test="no-cover"]').attributes('aria-label')).toBe('No cover');
    expect(rows[0]?.find('[data-test="isbn"]').exists()).toBe(false);
    expect(rows[0]?.find('[data-test="series"]').exists()).toBe(false);
    expect(rows[1]?.get('[data-test="priority"]').text()).toBe('Medium');
    expect(rows[1]?.get('[data-test="isbn"]').text()).toBe('9780441172719');
    expect(rows[1]?.get('[data-test="series"]').text()).toBe('Dune Chronicles #1');
    expect(rows[1]?.get('img').attributes('src')).toBe('https://covers.example/dune.jpg');
  });

  it('says so when the wishlist is empty', async () => {
    const { page } = await mountPage({ GET: vi.fn(() => ok([])) });
    expect(page.get('[data-test="empty"]').text()).toBe('Your wishlist is empty. Search for a book above to add one.');
  });

  it('opens quick add with the ISBN from the address', async () => {
    const { page } = await mountPage({ GET: vi.fn(() => ok([])) }, '?isbn=9780441172719');
    expect((page.get('[data-test="isbn-input"] input').element as HTMLInputElement).value).toBe('9780441172719');
  });

  it('keeps quick add closed without an ISBN in the address', async () => {
    const { page } = await mountPage({ GET: vi.fn(() => ok([])) });
    expect(page.find('[data-test="quick-add"]').exists()).toBe(false);
  });

  it('shows a failed load', async () => {
    const { page } = await mountPage({ GET: vi.fn(() => refused(500)) });
    expect(page.get('[data-test="failed"]').text()).toContain('500');
  });

  it('quick add inserts the new row in sorted order, then resets and closes the form', async () => {
    const post = vi.fn(() => ok({ id: 9, title: 'Archer', author: 'A. Writer', priority: 'High', primaryIsbn: '123', coverUrl: null }, 201));
    const { page } = await mountPage({ GET: vi.fn(() => ok([emma, dune])), POST: post });
    await openQuickAdd(page);
    expect(page.text()).toContain("can't find");
    await fill(page, 'title-input', ' Archer ');
    await fill(page, 'author-input', 'A. Writer');
    await fill(page, 'isbn-input', '123');
    page.findComponent({ name: 'VSelect' }).vm.$emit('update:modelValue', 'High');
    await page.get('[data-test="quick-add"]').trigger('submit');
    await flushPromises();
    expect(post).toHaveBeenCalledWith('/api/wishlist', {
      body: { title: 'Archer', author: 'A. Writer', priority: 'High', isbns: ['123'], coverUrl: null },
    });
    expect(titles(page)).toEqual(['Archer', 'Emma', 'Dune']);
    expect(page.find('[data-test="quick-add"]').exists()).toBe(false);
    expect(page.get('[data-test="notice"]').text()).toContain('Archer');
    await openQuickAdd(page);
    expect((page.get('[data-test="title-input"] input').element as HTMLInputElement).value).toBe('');
  });

  it('sends nothing for a blank title', async () => {
    const post = vi.fn();
    const { page } = await mountPage({ GET: vi.fn(() => ok([])), POST: post });
    await openQuickAdd(page);
    await fill(page, 'title-input', '   ');
    await page.get('[data-test="quick-add"]').trigger('submit');
    await flushPromises();
    expect(post).not.toHaveBeenCalled();
  });

  it('Bought removes the row and opens the new book', async () => {
    const post = vi.fn(() => ok({ bookId: 42 }));
    const { page, router } = await mountPage({ GET: vi.fn(() => ok([emma, dune])), POST: post });
    await page.findAll('[data-test="bought"]')[0]?.trigger('click');
    await flushPromises();
    expect(post).toHaveBeenCalledWith('/api/wishlist/{itemId}/bought', { params: { path: { itemId: 4 } } });
    expect(titles(page)).toEqual(['Dune']);
    expect(router.currentRoute.value.fullPath).toBe('/books/42');
  });

  it('Remove deletes the row', async () => {
    const del = vi.fn(() => ok());
    const { page } = await mountPage({ GET: vi.fn(() => ok([emma, dune])), DELETE: del });
    await page.findAll('[data-test="remove"]')[0]?.trigger('click');
    await flushPromises();
    expect(del).toHaveBeenCalledWith('/api/wishlist/{itemId}', { params: { path: { itemId: 4 } } });
    expect(titles(page)).toEqual(['Dune']);
  });

  it('shows a refused action above the page and keeps the row', async () => {
    const del = vi.fn(() => refused(400, { detail: 'Nope.' }));
    const { page } = await mountPage({ GET: vi.fn(() => ok([dune])), DELETE: del });
    await page.get('[data-test="remove"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('Nope.');
    expect(titles(page)).toEqual(['Dune']);
  });

  it('drops the row when Bought finds the item gone', async () => {
    const post = vi.fn(() => refused(404));
    const { page } = await mountPage({ GET: vi.fn(() => ok([emma, dune])), POST: post });
    await page.findAll('[data-test="bought"]')[0]?.trigger('click');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('That item is no longer on your wishlist.');
    expect(titles(page)).toEqual(['Dune']);
  });

  it('colours the Low priority chip secondary', async () => {
    const low = { ...dune, priority: 'Low' };
    const { page } = await mountPage({ GET: vi.fn(() => ok([low])) });
    expect(page.findComponent({ name: 'VChip' }).props('color')).toBe('secondary');
  });

  describe('Find a book to add', () => {
    const hit = {
      title: 'Dune', author: 'Frank Herbert', isbns: ['9780441172719'], coverUrl: 'https://covers.example/dune.jpg',
      source: 'Open Library', ownedBookId: 12, onWishlist: true,
    };
    const plain = { title: null, author: null, isbns: [], coverUrl: null, source: 'Open Library', ownedBookId: null, onWishlist: false };

    async function search(page: VueWrapper, text: string) {
      await fill(page, 'query-input', text);
      await page.get('[data-test="simple-search"]').trigger('submit');
      await flushPromises();
    }

    it('searches on submit, shows the candidates and their duplicate badges', async () => {
      const get = vi.fn((path: string) => (path === '/api/wishlist' ? ok([]) : ok([hit, plain])));
      const { page } = await mountPage({ GET: get });
      expect(page.get('[data-test="search"]').attributes('disabled')).toBeDefined();
      await search(page, ' 9780441172719 ');
      expect(get).toHaveBeenCalledWith('/api/wishlist/candidates', { params: { query: { q: '9780441172719' } } });
      const cards = page.findAll('[data-test="candidate"]');
      expect(cards).toHaveLength(2);
      expect(cards[0]?.get('[data-test="candidate-title"]').text()).toBe('Dune');
      expect(cards[0]?.get('[data-test="candidate-isbn"]').text()).toBe('9780441172719');
      expect(cards[0]?.get('[data-test="candidate-source"]').text()).toBe('Open Library');
      expect(cards[0]?.get('[data-test="candidate-owned"]').text()).toBe('Already in your library — View');
      expect(cards[0]?.get('[data-test="candidate-owned"]').attributes('href')).toBe('/app/books/12');
      expect(cards[0]?.get('[data-test="candidate-wishlisted"]').text()).toBe('Already on your wishlist');
      expect(cards[1]?.get('[data-test="candidate-title"]').text()).toBe('(no title)');
      expect(cards[1]?.get('[data-test="candidate-author"]').text()).toBe('(no author)');
      expect(cards[1]?.find('[data-test="candidate-owned"]').exists()).toBe(false);
      await page.get('[data-test="clear"]').trigger('click');
      expect(page.find('[data-test="candidate"]').exists()).toBe(false);
      expect(page.find('[data-test="clear"]').exists()).toBe(false);
    });

    it('Add posts the candidate at Medium priority and inserts the row in order', async () => {
      const get = vi.fn((path: string) => (path === '/api/wishlist' ? ok([emma]) : ok([hit])));
      const post = vi.fn(() => ok({ id: 9, title: 'Dune', author: 'Frank Herbert', priority: 'Medium', primaryIsbn: '9780441172719', coverUrl: hit.coverUrl }, 201));
      const { page } = await mountPage({ GET: get, POST: post });
      await search(page, 'dune');
      await page.get('[data-test="candidate-add"]').trigger('click');
      await flushPromises();
      expect(post).toHaveBeenCalledWith('/api/wishlist', {
        body: { title: 'Dune', author: 'Frank Herbert', priority: 'Medium', isbns: ['9780441172719'], coverUrl: hit.coverUrl },
      });
      expect(titles(page)).toEqual(['Emma', 'Dune']);
      expect(page.get('[data-test="notice"]').text()).toContain('Dune');
    });

    it('checks an advanced ISBN before asking the server, and sends the fields otherwise', async () => {
      const get = vi.fn((path: string) => (path === '/api/wishlist' ? ok([]) : ok([hit])));
      const { page } = await mountPage({ GET: get });
      await page.get('[data-test="toggle-advanced"]').trigger('click');
      await fill(page, 'adv-isbn', '12345');
      await page.get('[data-test="advanced-search"]').trigger('submit');
      await flushPromises();
      expect(page.get('[data-test="search-message"]').text())
        .toBe('ISBN must be 10 or 13 digits (optional trailing X for ISBN-10).');
      expect(get).toHaveBeenCalledTimes(1);
      await fill(page, 'adv-isbn', '');
      await fill(page, 'adv-title', 'Dune');
      await page.get('[data-test="advanced-search"]').trigger('submit');
      await flushPromises();
      expect(get).toHaveBeenLastCalledWith('/api/wishlist/candidates', {
        params: { query: { title: 'Dune', author: '', isbn: '' } },
      });
      expect(page.findAll('[data-test="candidate"]')).toHaveLength(1);
    });

    it('says so when nothing matches', async () => {
      const get = vi.fn((path: string) => (path === '/api/wishlist' ? ok([]) : ok([])));
      const { page } = await mountPage({ GET: get });
      await search(page, 'zzzz');
      expect(page.get('[data-test="no-matches"]').text())
        .toBe('No matches found. Try a different query, or use Quick add below.');
    });

    it('shows a failed search', async () => {
      const get = vi.fn((path: string) => (path === '/api/wishlist' ? ok([]) : refused(500)));
      const { page } = await mountPage({ GET: get });
      await search(page, 'dune');
      expect(page.get('[data-test="search-message"]').text()).toContain("the lookup service didn't respond");
    });
  });

  it('shows a validation problem from quick add', async () => {
    const post = vi.fn(() => refused(400, { errors: { Title: ['Title is too long.'] } }));
    const { page } = await mountPage({ GET: vi.fn(() => ok([])), POST: post });
    await openQuickAdd(page);
    await fill(page, 'title-input', 'X');
    await page.get('[data-test="quick-add"]').trigger('submit');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('Title is too long.');
    expect(page.find('[data-test="quick-add"]').exists()).toBe(true);
  });

  it('shows the gaps notice and reloads the list without dropping the gaps', async () => {
    const gaps = { gaps: [], openSeries: [] };
    const get = vi.fn((path: string) => ok(path === '/api/wishlist/gaps' ? gaps : [emma]));
    const post = vi.fn(() => ok({ added: 1 }));
    const { page } = await mountPage({ GET: get, POST: post });
    await page.get('[data-test="check-gaps"]').trigger('click');
    await flushPromises();
    get.mockImplementation((path: string) => ok(path === '/api/wishlist/gaps' ? gaps : [emma, dune]));
    page.findComponent({ name: 'WishlistGapsCard' }).vm.$emit('added', 'Added 1 stub to your wishlist.');
    await flushPromises();
    expect(page.get('[data-test="notice"]').text()).toContain('Added 1 stub to your wishlist.');
    expect(titles(page)).toEqual(['Emma', 'Dune']);
    expect(page.find('[data-test="gaps-empty"]').exists()).toBe(true);
  });

  it('shows a gaps failure as the page error', async () => {
    const { page } = await mountPage({ GET: vi.fn(() => ok([])) });
    page.findComponent({ name: 'WishlistGapsCard' }).vm.$emit('failed', 'Pick at least one slot.');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('Pick at least one slot.');
  });

  it('dismisses the notice', async () => {
    const post = vi.fn(() => ok({ id: 9, title: 'Archer', author: '', priority: 'Medium', primaryIsbn: null, coverUrl: null }, 201));
    const { page } = await mountPage({ GET: vi.fn(() => ok([])), POST: post });
    await openQuickAdd(page);
    await fill(page, 'title-input', 'Archer');
    await page.get('[data-test="quick-add"]').trigger('submit');
    await flushPromises();
    await page.get('[data-test="notice"] .v-alert__close button').trigger('click');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
  });
});
