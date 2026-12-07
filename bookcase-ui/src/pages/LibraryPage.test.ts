import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises as flushOnce, mount, type VueWrapper } from '@vue/test-utils';
import type { ComponentPublicInstance } from 'vue';
import { createMemoryHistory, createRouter, type Router } from 'vue-router';
import LibraryPage from './LibraryPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';
import { VRating } from 'vuetify/components';
import { mdiMagnify } from '../theme/icons';

enableAutoUnmount(afterEach);
afterEach(() => vi.unstubAllGlobals());

// The page's URL changes go through router.replace; mountPage records each one
// here so a flush can wait for them to finish rather than for a set time.
let navigations: Promise<unknown>[] = [];

async function flushPromises() {
  await flushOnce();
  while (navigations.length) await Promise.all(navigations.splice(0));
  await flushOnce();
}

const mort = {
  id: 9,
  title: 'Mort',
  subtitle: 'A Discworld Novel',
  author: 'Terry Pratchett',
  coverUrl: 'https://covers.example/mort.jpg',
  status: 'Read',
  rating: 4,
  workCount: 1,
  genres: ['Fantasy'],
  tags: ['discworld'],
  lentTo: 'Ada',
  removed: null,
};

const omnibus = {
  id: 12,
  title: 'Three Plays',
  subtitle: null,
  author: 'A. Writer',
  coverUrl: null,
  status: 'Unread',
  rating: 0,
  workCount: 3,
  genres: [],
  tags: [],
  lentTo: null,
  removed: 'Donated 3 Mar 2026',
};

type Result = { books: unknown[]; totalCount: number; totalPages: number; page: number };

function result(books: unknown[], overrides: Partial<Result> = {}): Result {
  return { books, totalCount: books.length, totalPages: 1, page: 1, ...overrides };
}

const filterOptions = {
  genres: [
    { id: 1, name: 'Fiction', parentGenreId: null },
    { id: 5, name: 'Crime', parentGenreId: 1 },
  ],
  tags: [{ id: 4, name: 'discworld' }],
  series: [{ id: 7, name: 'Discworld' }],
  authors: ['Terry Pratchett', 'A. Writer'],
};

// Answers each books or groups request with the next result, and the filter options with `filterOptions`.
function answering(...results: unknown[]) {
  // Copies, so a row the page patches does not change what a later test is served.
  const queue = structuredClone(results);
  return vi.fn((path: string) => {
    const data = path === '/api/library/filter-options' ? filterOptions : queue.shift();
    return Promise.resolve({ data, response: new Response(null, { status: 200 }) });
  });
}

function field(page: VueWrapper, test: string) {
  return page.getComponent(`[data-test="${test}"]`) as VueWrapper<ComponentPublicInstance<{ items: unknown[]; modelValue: unknown }>>;
}

// What a pick, a clear or a toggle does: the field announces its new value.
async function choose(page: VueWrapper, test: string, value: unknown) {
  field(page, test).vm.$emit('update:modelValue', value);
  await flushPromises();
}

function bookRequests(get: ReturnType<typeof vi.fn>) {
  return get.mock.calls.filter(([path]) => path === '/api/library/books');
}

// Browser Back, finished once the router has settled on the earlier URL.
async function goBack(router: Router) {
  const arrived = new Promise<void>((resolve) => {
    const stop = router.afterEach(() => {
      stop();
      resolve();
    });
  });
  router.back();
  await arrived;
  await flushPromises();
}

async function mountPage(get: ReturnType<typeof vi.fn>, url = '/library?group=None', width = 1200, put = vi.fn()) {
  window.innerWidth = width;
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/library', name: 'library', component: LibraryPage },
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
      { path: '/add', name: 'add', component: { render: () => null } },
    ],
  });
  await router.push(url);
  navigations = [];
  const navigate = router.replace.bind(router);
  const replace = vi.spyOn(router, 'replace').mockImplementation((to) => {
    const navigation = navigate(to);
    navigations.push(navigation);
    return navigation;
  });
  const follow = router.push.bind(router);
  const push = vi.spyOn(router, 'push').mockImplementation((to) => {
    const navigation = follow(to);
    navigations.push(navigation);
    return navigation;
  });
  const client = { GET: get, PUT: put } as unknown as ApiClient;
  const page = mount(LibraryPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return { page, router, replace, push };
}

describe('LibraryPage', () => {
  it('asks for the page named in the URL and shows each row read-only', async () => {
    const get = answering(result([mort, omnibus], { totalCount: 2 }));
    const { page } = await mountPage(get, '/library?group=None&q=mort&page=1');

    expect(get).toHaveBeenCalledWith('/api/library/books', { params: { query: { q: 'mort', page: 1 } } });
    const rows = page.findAll('[data-test="row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]?.get('[data-test="title"]').text()).toBe('Mort');
    expect(rows[0]?.get('[data-test="subtitle"]').text()).toBe('A Discworld Novel');
    expect(rows[0]?.get('[data-test="author"]').text()).toBe('Terry Pratchett');
    expect(rows[0]?.get('[data-test="genre"]').text()).toBe('Fantasy');
    expect(rows[0]?.get('[data-test="tag"]').text()).toBe('discworld');
    expect(rows[0]?.get('[data-test="status"]').text()).toBe('Read');
    expect(rows[0]?.get('[data-test="lent"]').text()).toBe('Lent to Ada');
    expect(rows[0]?.find('[data-test="removed"]').exists()).toBe(false);
    expect(rows[1]?.get('[data-test="subtitle"]').text()).toBe('3 works');
    expect(rows[1]?.get('[data-test="removed"]').text()).toBe('Donated 3 Mar 2026');
    expect(page.get('[data-test="showing"]').text()).toBe('Showing 1–2 of 2 books');
    expect(page.find('[data-test="pager"]').exists()).toBe(false);
  });

  it('sends no q when the search is empty', async () => {
    const get = answering(result([mort]));
    await mountPage(get);

    expect(get).toHaveBeenCalledWith('/api/library/books', { params: { query: { page: 1 } } });
  });

  it('links only the cover to the Vue book page', async () => {
    const { page } = await mountPage(answering(result([mort])));

    const links = page.findAll('a');
    expect(links).toHaveLength(1);
    expect(links[0]?.attributes('data-test')).toBe('cover-link');
    expect(links[0]?.attributes('href')).toBe('/app/books/9');
    expect(page.get('[data-test="title"]').element.closest('a')).toBeNull();
  });

  it('lays rows out as cards on a narrow screen', async () => {
    const { page } = await mountPage(answering(result([mort])), '/library?group=None', 400);

    expect(page.find('[data-test="table"]').exists()).toBe(false);
    expect(page.get('[data-test="cards"]').findAll('[data-test="row"]')).toHaveLength(1);
    expect(page.get('[data-test="cover-link"]').attributes('href')).toBe('/app/books/9');
  });

  it('commits the search on Enter, not on each keystroke, and replaces the URL', async () => {
    const get = answering(result([mort]), result([omnibus]));
    const { page, router, replace, push } = await mountPage(get, '/library?group=None&page=1');

    const box = page.get('[data-test="search"] input');
    await box.setValue(' plays ');
    expect(bookRequests(get)).toHaveLength(1);
    expect(replace).not.toHaveBeenCalled();

    await box.trigger('keydown', { key: 'Enter' });
    await flushPromises();

    expect(replace).toHaveBeenCalledWith({ query: { group: 'None', q: 'plays' } });
    expect(push).not.toHaveBeenCalled();
    expect(router.currentRoute.value.query).toEqual({ group: 'None', q: 'plays' });
    expect(get).toHaveBeenLastCalledWith('/api/library/books', { params: { query: { q: 'plays', page: 1 } } });
    expect(page.get('[data-test="title"]').text()).toBe('Three Plays');
  });

  it('starts a new search on page 1 and drops the page from the URL', async () => {
    const get = answering(result([mort], { totalCount: 45, totalPages: 3, page: 2 }), result([omnibus]));
    const { page, router } = await mountPage(get, '/library?group=None&page=2');

    await page.get('[data-test="search"] input').setValue('plays');
    await page.get('[data-test="search"] input').trigger('keydown', { key: 'Enter' });
    await flushPromises();

    expect(router.currentRoute.value.query).toEqual({ group: 'None', q: 'plays' });
  });

  it('pages with Previous and Next, replacing the URL and leaving page 1 out of it', async () => {
    const get = answering(
      result([mort], { totalCount: 45, totalPages: 3 }),
      result([omnibus], { totalCount: 45, totalPages: 3, page: 2 }),
      result([mort], { totalCount: 45, totalPages: 3 }),
    );
    const { page, router, replace, push } = await mountPage(get);

    expect(page.get('[data-test="showing"]').text()).toBe('Showing 1–20 of 45 books');
    expect(page.get('[data-test="previous"]').attributes('disabled')).toBeDefined();

    await page.get('[data-test="next"]').trigger('click');
    await flushPromises();
    expect(replace).toHaveBeenLastCalledWith({ query: { group: 'None', page: '2' } });
    expect(router.currentRoute.value.query).toEqual({ group: 'None', page: '2' });
    expect(get).toHaveBeenLastCalledWith('/api/library/books', { params: { query: { page: 2 } } });
    expect(page.get('[data-test="showing"]').text()).toBe('Showing 21–40 of 45 books');

    await page.get('[data-test="previous"]').trigger('click');
    await flushPromises();
    expect(router.currentRoute.value.query).toEqual({ group: 'None' });
    expect(push).not.toHaveBeenCalled();
  });

  it('keeps the search when paging', async () => {
    const get = answering(
      result([mort], { totalCount: 45, totalPages: 3 }),
      result([omnibus], { totalCount: 45, totalPages: 3, page: 2 }),
    );
    const { page, router } = await mountPage(get, '/library?group=None&q=a');

    await page.get('[data-test="next"]').trigger('click');
    await flushPromises();

    expect(router.currentRoute.value.query).toEqual({ group: 'None', q: 'a', page: '2' });
  });

  it('writes the page the server clamped to back into the URL', async () => {
    const get = answering(result([mort], { totalCount: 21, totalPages: 2, page: 2 }));
    const { router, replace } = await mountPage(get, '/library?group=None&page=9');

    expect(replace).toHaveBeenCalledWith({ query: { group: 'None', page: '2' } });
    expect(router.currentRoute.value.query).toEqual({ group: 'None', page: '2' });
    expect(bookRequests(get)).toHaveLength(1);
  });

  it('shows the rating of each row', async () => {
    const { page } = await mountPage(answering(result([mort, omnibus])));

    const ratings = page.findAllComponents(VRating).map((rating) => rating.props('modelValue'));
    expect(ratings).toEqual([4, 0]);
  });

  it('reloads on Enter in an unchanged search', async () => {
    const get = answering(result([mort]), result([mort]));
    const { page, replace } = await mountPage(get, '/library?group=None&q=mort');

    await page.get('[data-test="search"] input').trigger('keydown', { key: 'Enter' });
    await flushPromises();

    expect(replace).not.toHaveBeenCalled();
    expect(bookRequests(get)).toHaveLength(2);
  });

  it('asks for the filters in the URL, and fills the dropdowns once', async () => {
    const get = answering(result([mort]));
    const { page } = await mountPage(get, '/library?group=None&category=Fiction&genre=-1&tag=4&series=7&status=Read&author=A.%20Writer&removed=true');

    expect(get).toHaveBeenCalledWith('/api/library/books', {
      params: { query: { category: 'Fiction', genre: -1, tag: 4, series: 7, status: 'Read', author: 'A. Writer', removed: true, page: 1 } },
    });
    expect(get.mock.calls.filter(([path]) => path === '/api/library/filter-options')).toHaveLength(1);
    expect(field(page, 'genre-filter').props('items')).toHaveLength(4);
    expect(field(page, 'series-filter').props('items')).toHaveLength(3);
    expect(field(page, 'removed-filter').props('modelValue')).toBe(true);
  });

  it('replaces the URL on a filter change, back at page 1, and sends the filter', async () => {
    const get = answering(
      result([mort], { totalCount: 45, totalPages: 3, page: 2 }),
      result([omnibus]),
      result([mort]),
      result([mort]),
      result([mort]),
    );
    const { page, router, replace, push } = await mountPage(get, '/library?group=None&q=a&page=2');

    await choose(page, 'genre-filter', 5);
    expect(replace).toHaveBeenLastCalledWith({ query: { group: 'None', q: 'a', genre: '5' } });
    expect(router.currentRoute.value.query).toEqual({ group: 'None', q: 'a', genre: '5' });
    expect(get).toHaveBeenLastCalledWith('/api/library/books', { params: { query: { q: 'a', genre: 5, page: 1 } } });

    await choose(page, 'category', 'NonFiction');
    await choose(page, 'status-filter', 'Unread');
    await choose(page, 'tag-filter', 4);
    await choose(page, 'removed-filter', true);
    expect(router.currentRoute.value.query).toEqual({
      group: 'None', q: 'a', genre: '5', category: 'NonFiction', status: 'Unread', tag: '4', removed: 'true',
    });
    expect(push).not.toHaveBeenCalled();
  });

  it('commits the author on a picked suggestion or a clear, not on typed text', async () => {
    const get = answering(result([mort]), result([omnibus]), result([mort]));
    const { page, router, replace } = await mountPage(get);

    await page.get('[data-test="author-filter"] input').setValue('Terry');
    await flushPromises();
    expect(replace).not.toHaveBeenCalled();

    await choose(page, 'author-filter', 'Terry Pratchett');
    expect(router.currentRoute.value.query).toEqual({ group: 'None', author: 'Terry Pratchett' });
    expect(get).toHaveBeenLastCalledWith('/api/library/books', { params: { query: { author: 'Terry Pratchett', page: 1 } } });

    await choose(page, 'author-filter', null);
    expect(router.currentRoute.value.query).toEqual({ group: 'None' });
  });

  it('clears the search and every filter', async () => {
    const get = answering(result([mort], { totalCount: 45, totalPages: 3, page: 2 }), []);
    const { page, router } = await mountPage(get, '/library?group=None&q=a&genre=5&removed=true&page=2');

    await page.get('[data-test="clear-filters"]').trigger('click');
    await flushPromises();

    expect(router.currentRoute.value.query).toEqual({});
    expect(get).toHaveBeenLastCalledWith('/api/library/groups', { params: { query: { group: 'Author' } } });
    expect((page.get('[data-test="search"] input').element as HTMLInputElement).value).toBe('');
  });

  it('reverts author text that was typed but not picked when the field loses focus', async () => {
    // Vuetify sizes and positions an open menu from these, which jsdom lacks.
    vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
    vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn(); });
    const { page } = await mountPage(answering(result([mort])));
    const input = page.get('[data-test="author-filter"] input');
    const text = () => (input.element as HTMLInputElement).value;

    await input.trigger('focus');
    await input.setValue('Terry');
    expect(text()).toBe('Terry');

    await input.trigger('blur');
    await flushPromises();
    expect(text()).toBe('');
  });

  describe('grouped by author or genre', () => {
    const groups = [
      { key: 'Terry Pratchett', label: 'Terry Pratchett', count: 3 },
      { key: 'Iain M. Banks', label: 'Iain M. Banks', count: 1 },
    ];

    it('lists the groups with their book counts, and leaves Author out of the URL', async () => {
      const get = answering(groups);
      const { page, router } = await mountPage(get, '/library?q=a&status=Read');

      expect(get).toHaveBeenCalledWith('/api/library/groups', { params: { query: { q: 'a', status: 'Read', group: 'Author' } } });
      expect(bookRequests(get)).toHaveLength(0);
      expect(page.findAll('[data-test="group-row"]').map((row) => row.text())).toEqual([
        'Terry Pratchett3 books',
        'Iain M. Banks1 book',
      ]);
      expect(page.find('[data-test="pager"]').exists()).toBe(false);
      expect(router.currentRoute.value.query).toEqual({ q: 'a', status: 'Read' });
    });

    it('draws each group as a tappable row with a count pill and a chevron', async () => {
      const { page } = await mountPage(answering(groups), '/library');

      const rows = page.findAll('[data-test="group-row"]');
      expect(rows[0]!.get('.library__title').text()).toBe('Terry Pratchett');
      expect(rows[0]!.get('[data-test="group-count"]').classes()).toContain('v-chip');
      expect(rows[0]!.get('[data-test="group-count"]').text()).toBe('3 books');
      expect(rows[0]!.find('.v-list-item__append .v-icon').exists()).toBe(true);
      expect(rows[0]!.classes()).toContain('v-list-item--link');
      expect(page.get('[data-test="groups"]').classes()).toContain('v-card');
    });

    it('renders every group in the page flow, not in a box of its own', async () => {
      const many = Array.from({ length: 100 }, (_, i) => ({ key: `a${i}`, label: `Author ${i}`, count: 1 }));
      const { page } = await mountPage(answering(many), '/library');

      expect(page.findAll('[data-test="group-row"]')).toHaveLength(100);
      const style = page.get('[data-test="groups"]').attributes('style') ?? '';
      expect(style).not.toContain('height');
    });

    it('drills an author row into the flat list with a pushed URL, carrying the filters', async () => {
      const get = answering(groups, result([mort]), groups);
      const { page, router, replace, push } = await mountPage(get, '/library?q=a&status=Read&page=2');

      await page.findAll('[data-test="group-row"]')[1]?.trigger('click');
      await flushPromises();

      expect(push).toHaveBeenCalledWith({ query: { q: 'a', status: 'Read', group: 'None', author: 'Iain M. Banks' } });
      expect(replace).not.toHaveBeenCalled();
      expect(router.currentRoute.value.query).toEqual({ q: 'a', status: 'Read', group: 'None', author: 'Iain M. Banks' });
      expect(get).toHaveBeenLastCalledWith('/api/library/books', {
        params: { query: { q: 'a', status: 'Read', author: 'Iain M. Banks', page: 1 } },
      });
      expect(page.findAll('[data-test="row"]')).toHaveLength(1);

      await goBack(router);
      await flushPromises();
      expect(page.findAll('[data-test="group-row"]')).toHaveLength(2);
    });

    it('drills a genre row by its id, and the no-genre row as -1', async () => {
      const genreGroups = [
        { key: '5', label: 'Crime', count: 2 },
        { key: '_none', label: '(no genre)', count: 1 },
      ];
      const get = answering(genreGroups, result([mort]), genreGroups, result([mort]));
      const { page, router } = await mountPage(get, '/library?group=Genre');

      await page.findAll('[data-test="group-row"]')[0]?.trigger('click');
      await flushPromises();
      expect(router.currentRoute.value.query).toEqual({ group: 'None', genre: '5' });

      await goBack(router);
      await flushPromises();
      await page.findAll('[data-test="group-row"]')[1]?.trigger('click');
      await flushPromises();
      expect(router.currentRoute.value.query).toEqual({ group: 'None', genre: '-1' });
    });

    it('replaces the URL when the grouping changes, back at page 1', async () => {
      const get = answering(result([mort], { totalCount: 45, totalPages: 3, page: 2 }), groups, result([mort]));
      const { page, router, replace, push } = await mountPage(get, '/library?group=None&page=2');

      await choose(page, 'group-by', 'Genre');
      expect(replace).toHaveBeenLastCalledWith({ query: { group: 'Genre' } });
      expect(get).toHaveBeenLastCalledWith('/api/library/groups', { params: { query: { group: 'Genre' } } });

      await choose(page, 'group-by', 'None');
      expect(router.currentRoute.value.query).toEqual({ group: 'None' });
      expect(push).not.toHaveBeenCalled();
    });

    it('lists the books of a specific series in reading order whatever the grouping', async () => {
      const get = answering(result([mort]));
      const { page } = await mountPage(get, '/library?series=7');

      expect(get).toHaveBeenCalledWith('/api/library/books', { params: { query: { series: 7, page: 1 } } });
      expect(page.findAll('[data-test="row"]')).toHaveLength(1);
    });

    it('shows the empty state when no group matches', async () => {
      const { page } = await mountPage(answering([]), '/library');

      expect(page.get('[data-test="empty"]').text()).toContain('No books found.');
    });

    it('says so when the groups cannot be loaded', async () => {
      const get = vi.fn().mockResolvedValue({ error: {}, response: new Response(null, { status: 500 }) });
      const { page } = await mountPage(get, '/library');

      expect(page.get('[data-test="failed"]').text()).toContain('500');
    });
  });

  it('keeps listing when the filter options cannot be loaded', async () => {
    const get = vi.fn((path: string) =>
      path === '/api/library/filter-options'
        ? Promise.reject(new TypeError('offline'))
        : Promise.resolve({ data: result([mort]), response: new Response(null, { status: 200 }) }));
    const { page } = await mountPage(get);

    expect(page.findAll('[data-test="row"]')).toHaveLength(1);
    expect(field(page, 'genre-filter').props('items')).toHaveLength(2);
  });

  it('folds the filters behind a Filters toggle on a narrow screen, keeping the search', async () => {
    const { page } = await mountPage(answering(result([mort])), '/library?group=None', 400);

    expect(page.find('[data-test="search"]').exists()).toBe(true);
    expect(page.find('[data-test="genre-filter"]').exists()).toBe(false);

    await page.get('[data-test="toggle-filters"]').trigger('click');
    expect(page.find('[data-test="genre-filter"]').exists()).toBe(true);
  });

  it('puts Filters and Clear filters side by side on a narrow screen, inside the filter panel', async () => {
    const { page } = await mountPage(answering(result([mort])), '/library?group=None', 400);

    const panel = page.get('[data-test="filters-panel"]');
    expect(panel.classes()).toContain('v-card');
    const toggle = panel.get('[data-test="toggle-filters"]');
    const clear = panel.get('[data-test="clear-filters"]');
    expect(page.findAll('[data-test="clear-filters"]')).toHaveLength(1);
    // The two buttons are the halves of one row.
    expect(toggle.element.parentElement?.classList).toContain('v-col--cols-6');
    expect(clear.element.parentElement?.classList).toContain('v-col--cols-6');
    expect(toggle.element.parentElement?.nextElementSibling).toBe(clear.element.parentElement);
  });

  it('gives the search box a magnifier and a placeholder shown before focus', async () => {
    const { page } = await mountPage(answering(result([mort])), '/library?group=None');

    const search = page.getComponent('[data-test="search"]') as VueWrapper<ComponentPublicInstance<{ prependInnerIcon: unknown; persistentPlaceholder: boolean }>>;
    expect(search.props('prependInnerIcon')).toBe(mdiMagnify);
    expect(search.props('persistentPlaceholder')).toBe(true);
    expect(page.get('[data-test="search"] input').attributes('placeholder')).toBe('Title or author...');
  });

  it('shows Status as a solid menu button in the status colour', async () => {
    const { page } = await mountPage(answering(result([mort, omnibus])), '/library?group=None');

    const [read, unread] = page.findAll('[data-test="status"]');
    expect(read!.element.tagName).toBe('BUTTON');
    expect(read!.classes()).toEqual(expect.arrayContaining(['v-btn--variant-flat', 'bg-success']));
    expect(read!.find('.v-btn__append').exists()).toBe(true);
    expect(read!.attributes('aria-haspopup')).toBe('menu');
    expect(unread!.classes()).toContain('library-status--neutral');
  });

  it('shows the empty state with a link to the Add page', async () => {
    const { page } = await mountPage(answering(result([], { totalCount: 0 })));

    expect(page.get('[data-test="empty"]').text()).toContain('No books found.');
    expect(page.get('[data-test="add-first"]').attributes('href')).toBe('/app/add');
    expect(page.find('[data-test="pager"]').exists()).toBe(false);
  });

  it('shows a spinner while loading', async () => {
    const get = vi.fn().mockReturnValue(new Promise(() => undefined));
    const { page } = await mountPage(get);

    expect(page.find('[data-test="loading"]').exists()).toBe(true);
  });

  it('says so when the server refuses', async () => {
    const get = vi.fn().mockResolvedValue({ error: {}, response: new Response(null, { status: 500 }) });
    const { page } = await mountPage(get);

    expect(page.get('[data-test="failed"]').text()).toContain('500');
  });

  it('says so when the server cannot be reached', async () => {
    const get = vi.fn().mockRejectedValue(new TypeError('offline'));
    const { page } = await mountPage(get);

    expect(page.get('[data-test="failed"]').text()).toContain('Could not reach the server');
  });

  describe('inline actions', () => {
    beforeEach(() => {
      vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
      vi.stubGlobal('ResizeObserver', class { observe = vi.fn(); unobserve = vi.fn(); disconnect = vi.fn(); });
    });

    afterEach(() => {
      document.body.innerHTML = '';
    });

    const saved = () => vi.fn().mockResolvedValue({ response: new Response(null, { status: 204 }) });

    // The menu and the dialog render in an overlay outside the page's own element.
    function overlay(test: string) {
      return document.body.querySelector<HTMLElement>(`[data-test="${test}"]`);
    }

    function rowRatings(page: VueWrapper) {
      return page.findAll('[data-test="row"]').map((row) => row.getComponent(VRating).props('modelValue'));
    }

    async function pickStatus(page: VueWrapper, row: number, status: string) {
      await page.findAll('[data-test="row"]')[row]?.get('[data-test="status"]').trigger('click');
      await flushPromises();
      overlay(`status-option-${status}`)?.click();
      await flushPromises();
    }

    it('sets another status in place without reloading the list', async () => {
      const get = answering(result([mort, omnibus], { totalCount: 2 }));
      const put = saved();
      const { page } = await mountPage(get, '/library?group=None&status=Read', 1200, put);

      await pickStatus(page, 0, 'Reading');

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/status', { params: { path: { bookId: 9 } }, body: { status: 'Reading' } });
      expect(page.findAll('[data-test="row"]')[0]?.get('[data-test="status"]').text()).toBe('Reading');
      expect(bookRequests(get)).toHaveLength(1);
    });

    it('asks for a rating and notes when Read is picked, and makes one call', async () => {
      const put = saved();
      const { page } = await mountPage(answering(result([mort, omnibus])), '/library?group=None', 1200, put);

      await pickStatus(page, 1, 'Read');

      expect(put).not.toHaveBeenCalled();
      const stars = document.body.querySelectorAll<HTMLElement>('[data-test="mark-read-rating"] .v-rating__item button');
      stars[2]?.click();
      await flushPromises();
      const notes = document.body.querySelector<HTMLTextAreaElement>('[data-test="mark-read-notes"] textarea');
      expect(notes).not.toBeNull();
      notes!.value = 'Fun';
      notes!.dispatchEvent(new Event('input'));
      await flushPromises();
      overlay('mark-read-save')?.click();
      await flushPromises();

      expect(put).toHaveBeenCalledTimes(1);
      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/mark-read', { params: { path: { bookId: 12 } }, body: { rating: 3, notes: 'Fun' } });
      const row = page.findAll('[data-test="row"]')[1];
      expect(row?.get('[data-test="status"]').text()).toBe('Read');
      expect(rowRatings(page)).toEqual([4, 3]);
    });

    it('starts the Mark as read dialog at the book\'s own rating, and saves without a change', async () => {
      const put = saved();
      const reading = { ...mort, status: 'Reading' };
      const { page } = await mountPage(answering(result([reading])), '/library?group=None', 1200, put);

      await pickStatus(page, 0, 'Read');
      overlay('mark-read-save')?.click();
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/mark-read', { params: { path: { bookId: 9 } }, body: { rating: 4, notes: null } });
      expect(page.get('[data-test="status"]').text()).toBe('Read');
    });

    it('does nothing when a row\'s own status is picked', async () => {
      const put = saved();
      const { page } = await mountPage(answering(result([mort])), '/library?group=None', 1200, put);

      await pickStatus(page, 0, 'Read');

      expect(put).not.toHaveBeenCalled();
      expect(overlay('mark-read-save')).toBeNull();
    });

    it('changes nothing when the Mark as read dialog is cancelled', async () => {
      const put = saved();
      const { page } = await mountPage(answering(result([omnibus])), '/library?group=None', 1200, put);

      await pickStatus(page, 0, 'Read');
      overlay('mark-read-cancel')?.click();
      await flushPromises();

      expect(put).not.toHaveBeenCalled();
      expect(page.get('[data-test="status"]').text()).toBe('Unread');
    });

    it('sets the rating of a row in place', async () => {
      const put = saved();
      const { page } = await mountPage(answering(result([mort, omnibus])), '/library?group=None', 1200, put);

      page.findAllComponents(VRating)[1]?.vm.$emit('update:modelValue', 5);
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/rating', { params: { path: { bookId: 12 } }, body: { rating: 5 } });
      expect(rowRatings(page)).toEqual([4, 5]);
    });

    it('shows a refusal above the rows and leaves the row as it was', async () => {
      const put = vi.fn().mockResolvedValue({
        error: { errors: { rating: ['Rating must be between 0 and 5.'] } },
        response: new Response(null, { status: 400 }),
      });
      const { page } = await mountPage(answering(result([mort])), '/library?group=None', 1200, put);

      page.getComponent(VRating).vm.$emit('update:modelValue', 2);
      await flushPromises();

      expect(page.get('[data-test="action-error"]').text()).toContain('Rating must be between 0 and 5.');
      expect(page.getComponent(VRating).props('modelValue')).toBe(4);
    });

    it('says so when the server cannot be reached', async () => {
      const put = vi.fn().mockRejectedValue(new TypeError('offline'));
      const { page } = await mountPage(answering(result([mort])), '/library?group=None', 1200, put);

      await pickStatus(page, 0, 'Reference');

      expect(page.get('[data-test="action-error"]').text()).toContain('Check your connection');
      expect(page.get('[data-test="status"]').text()).toBe('Read');
    });
  });
});
