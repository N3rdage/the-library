import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import BookshopPage from './BookshopPage.vue';
import * as catalogStore from '../catalog/catalogStore';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../catalog/catalogStore', () => ({
  getCatalogMeta: vi.fn(),
  refreshCatalog: vi.fn(),
  findBookByIsbn: vi.fn(),
  searchAuthors: vi.fn(),
  findBooksByAuthor: vi.fn(),
  searchBooksByTitle: vi.fn(),
  getSeriesGaps: vi.fn(),
}));

vi.mock('../scan/IsbnScanDialog.vue', () => ({
  default: {
    emits: ['isbn', 'close'],
    template: '<button data-test="scan-code" @click="$emit(\'isbn\', \'9780441172719\')">code</button>',
  },
}));

const cached = {
  version: 'abc',
  syncedAt: '2026-06-01T10:00:00Z',
  latestUpdatedAt: '2026-05-31T09:00:00Z',
  bookCount: 1234,
  authorCount: 400,
};

let pinia: Pinia;

function setOnline(online: boolean) {
  vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(online);
}

async function mountPage() {
  // The built app's base is '/app/' (vite.config.ts); the links render under it.
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/books/:id', name: 'book-detail', component: { render: () => null } },
      { path: '/add', name: 'add', component: { render: () => null } },
      { path: '/wishlist', name: 'wishlist', component: { render: () => null } },
    ],
  });
  const page = mount(BookshopPage, { global: { plugins: [pinia, router, createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

describe('BookshopPage', () => {
  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
    setOnline(true);
    vi.mocked(catalogStore.getCatalogMeta).mockResolvedValue(cached);
    vi.mocked(catalogStore.refreshCatalog).mockResolvedValue(cached);
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('shows how many books are cached and when they were synced', async () => {
    const page = await mountPage();

    expect(page.get('h1').text()).toBe('Bookshop');
    expect(page.get('[data-test="book-count"]').text()).toContain('1234');
    expect(page.get('[data-test="last-synced"]').text()).toContain('2026');
  });

  it('refreshes when opened online', async () => {
    await mountPage();

    expect(catalogStore.refreshCatalog).toHaveBeenCalledTimes(1);
  });

  it('refreshes when the button is pressed', async () => {
    const page = await mountPage();

    await page.get('[data-test="refresh"]').trigger('click');
    await flushPromises();

    expect(catalogStore.refreshCatalog).toHaveBeenCalledTimes(2);
  });

  it('puts a small Refresh under the sync line and fills the selected mode', async () => {
    const page = await mountPage();

    const refresh = page.get('[data-test="refresh"]');
    expect(refresh.classes()).toContain('v-btn--size-small');
    expect(refresh.classes()).not.toContain('v-btn--block');
    expect(page.get('.bookshop__card').find('[data-test="refresh"]').exists()).toBe(true);

    expect(page.get('[data-test="mode-isbn"]').classes()).toContain('bg-primary');
    expect(page.get('[data-test="mode-author"]').classes()).not.toContain('bg-primary');
  });

  it('disables the button while refreshing', async () => {
    let finish: (meta: typeof cached) => void = () => undefined;
    vi.mocked(catalogStore.refreshCatalog).mockReturnValue(new Promise((resolve) => (finish = resolve)));
    const page = await mountPage();

    expect(page.get('[data-test="refresh"]').attributes('disabled')).toBeDefined();

    finish(cached);
    await flushPromises();
    expect(page.get('[data-test="refresh"]').attributes('disabled')).toBeUndefined();
  });

  it('says it is offline, shows what is saved and does not refresh', async () => {
    setOnline(false);
    const page = await mountPage();

    expect(page.get('[data-test="offline-note"]').text()).toBe('Offline: showing the catalogue saved on this device');
    expect(page.get('[data-test="book-count"]').text()).toContain('1234');
    expect(catalogStore.refreshCatalog).not.toHaveBeenCalled();
  });

  it('shows an empty state when nothing is saved and offline', async () => {
    setOnline(false);
    vi.mocked(catalogStore.getCatalogMeta).mockResolvedValue(undefined);
    const page = await mountPage();

    expect(page.get('[data-test="empty"]').text()).toContain('offline');
    expect(page.find('[data-test="book-count"]').exists()).toBe(false);
  });

  describe('ISBN lookup', () => {
    const dune = {
      book: {
        id: 1,
        title: 'Dune',
        primaryAuthor: 'Frank Herbert',
        allAuthors: [{ name: 'Frank Herbert', role: 'Author' }],
        status: 'Read',
        rating: 0,
        isbns: ['9780441172719'],
        seriesId: 1,
        seriesOrder: 1,
        editions: [{ id: 5, isbn: '9780441172719', format: 'Paperback', coverUrl: null, editionNumber: 2 }],
      },
      seriesName: 'Dune Chronicles',
    };

    async function lookUp(page: Awaited<ReturnType<typeof mountPage>>, text: string) {
      await page.get('[data-test="isbn"] input').setValue(text);
      await page.get('[data-test="look-up"]').trigger('click');
      await flushPromises();
    }

    it('shows the book, its series and its editions from the saved catalogue', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(dune);
      const page = await mountPage();

      await lookUp(page, '978-0-441-17271-9');

      expect(catalogStore.findBookByIsbn).toHaveBeenCalledWith('9780441172719');
      expect(page.get('[data-test="found-title"]').text()).toBe('Dune');
      expect(page.get('[data-test="found-author"]').text()).toBe('Frank Herbert');
      expect(page.get('[data-test="found-series"]').text()).toBe('Dune Chronicles, book 1');
      expect(page.get('[data-test="found-editions"]').text()).toBe('Paperback, edition 2');
    });

    it('links an owned match to its book page', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(dune);
      const page = await mountPage();

      await lookUp(page, '9780441172719');

      expect(page.get('[data-test="found-view"]').attributes('href')).toBe('/app/books/1');
    });

    it('looks up on Enter', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(dune);
      const page = await mountPage();

      await page.get('[data-test="isbn"] input').setValue('9780441172719');
      await page.get('[data-test="isbn"] input').trigger('keydown.enter');
      await flushPromises();

      expect(page.find('[data-test="found"]').exists()).toBe(true);
    });

    it('says when the ISBN is not in the collection', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(undefined);
      const page = await mountPage();

      await lookUp(page, '9780000000002');

      expect(page.get('[data-test="not-found"]').text()).toContain('Not in your library');
      expect(page.get('[data-test="not-found"]').text()).toContain('ISBN 9780000000002');
    });

    it('offers to add a missing ISBN to the library or the wishlist', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(undefined);
      const page = await mountPage();

      await lookUp(page, '9780000000002');

      expect(page.get('[data-test="missing-add"]').attributes('href')).toBe('/app/add?isbn=9780000000002');
      expect(page.get('[data-test="missing-wishlist"]').attributes('href')).toBe('/app/wishlist?isbn=9780000000002');
      expect(page.find('[data-test="missing-offline"]').exists()).toBe(false);
    });

    it('disables both buttons and says adding needs a connection when offline', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(undefined);
      setOnline(false);
      const page = await mountPage();

      await lookUp(page, '9780000000002');

      expect(page.get('[data-test="missing-add"]').classes()).toContain('v-btn--disabled');
      expect(page.get('[data-test="missing-wishlist"]').classes()).toContain('v-btn--disabled');
      expect(page.get('[data-test="missing-offline"]').text()).toBe('Adding needs a connection.');
    });

    it('shows the read status of the found book', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(dune);
      const page = await mountPage();

      await lookUp(page, '9780441172719');

      expect(page.get('[data-test="found-status"]').text()).toBe('Read');
    });

    it('shows no status chip when the status is empty', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue({ ...dune, book: { ...dune.book, status: '' } });
      const page = await mountPage();

      await lookUp(page, '9780441172719');

      expect(page.find('[data-test="found-status"]').exists()).toBe(false);
    });

    it('asks for a 10- or 13-digit ISBN without looking', async () => {
      const page = await mountPage();

      await lookUp(page, '1234');

      expect(page.get('[data-test="lookup-problem"]').text()).toBe('Enter a 10- or 13-digit ISBN.');
      expect(catalogStore.findBookByIsbn).not.toHaveBeenCalled();
    });

    it('looks up a scanned code', async () => {
      vi.mocked(catalogStore.findBookByIsbn).mockResolvedValue(dune);
      const page = await mountPage();

      await page.get('[data-test="scan"]').trigger('click');
      await page.get('[data-test="scan-code"]').trigger('click');
      await flushPromises();

      expect(catalogStore.findBookByIsbn).toHaveBeenCalledWith('9780441172719');
      expect(page.find('[data-test="scan-code"]').exists()).toBe(false);
      expect(page.get('[data-test="found-title"]').text()).toBe('Dune');
    });

    it('offers no lookup when no catalogue is saved', async () => {
      vi.mocked(catalogStore.getCatalogMeta).mockResolvedValue(undefined);
      setOnline(false);
      const page = await mountPage();

      expect(page.find('[data-test="isbn"]').exists()).toBe(false);
      expect(page.find('[data-test="look-up"]').exists()).toBe(false);
    });
  });

  describe('author and title search', () => {
    const king = { id: 1, name: 'Stephen King', canonicalId: 1, bookCount: 2 };
    const rage = {
      id: 3,
      title: 'Rage',
      primaryAuthor: 'Richard Bachman',
      allAuthors: [{ name: 'Richard Bachman', role: 'Author' }],
      status: 'Read',
      rating: 0,
      isbns: [],
      seriesId: null,
      seriesOrder: null,
    };

    async function searchFor(page: Awaited<ReturnType<typeof mountPage>>, mode: 'author' | 'title', text: string) {
      await page.get(`[data-test="mode-${mode}"]`).trigger('click');
      await flushPromises();
      await page.get('[data-test="search"] input').setValue(text);
      await flushPromises();
    }

    it('finds an author by a pen name and lists their books', async () => {
      vi.mocked(catalogStore.searchAuthors).mockResolvedValue([king]);
      vi.mocked(catalogStore.findBooksByAuthor).mockResolvedValue([rage]);
      const page = await mountPage();

      await searchFor(page, 'author', 'Bachman');
      expect(catalogStore.searchAuthors).toHaveBeenLastCalledWith('Bachman');
      expect(page.get('[data-test="author-hit"]').text()).toContain('Stephen King');

      await page.get('[data-test="author-hit"]').trigger('click');
      await flushPromises();

      expect(catalogStore.findBooksByAuthor).toHaveBeenCalledWith(1);
      expect(page.get('[data-test="picked-author"]').text()).toBe('Stephen King');
      expect(page.get('[data-test="book-hits"]').text()).toContain('Rage');
      expect(page.get('[data-test="book-hit"]').attributes('href')).toBe('/app/books/3');
      expect(page.get('[data-test="book-status"]').text()).toBe('Read');
    });

    it('lists books matching a title', async () => {
      vi.mocked(catalogStore.searchBooksByTitle).mockResolvedValue([rage]);
      const page = await mountPage();

      await searchFor(page, 'title', 'rag');

      expect(catalogStore.searchBooksByTitle).toHaveBeenLastCalledWith('rag');
      expect(page.get('[data-test="book-hits"]').text()).toContain('Rage');
      expect(page.get('[data-test="book-hits"]').text()).toContain('Richard Bachman');
      expect(page.get('[data-test="book-hit"]').attributes('href')).toBe('/app/books/3');
      expect(page.get('[data-test="book-status"]').text()).toBe('Read');
    });

    it('says when nothing matches', async () => {
      vi.mocked(catalogStore.searchBooksByTitle).mockResolvedValue([]);
      const page = await mountPage();

      await searchFor(page, 'title', 'zzz');

      expect(page.get('[data-test="no-matches"]').text()).toBe('Nothing in your collection matches.');
    });
  });

  describe('series gaps', () => {
    const dune = { seriesId: 1, seriesName: 'Dune', seriesType: 'Series', expectedCount: 6, ownedCount: 4, missingOrders: [2, 6] };

    async function openGaps(page: Awaited<ReturnType<typeof mountPage>>) {
      await page.get('[data-test="mode-gaps"]').trigger('click');
      await flushPromises();
    }

    it('lists each series with how many are owned and the missing numbers', async () => {
      vi.mocked(catalogStore.getSeriesGaps).mockResolvedValue([dune]);
      const page = await mountPage();

      await openGaps(page);

      const row = page.get('[data-test="gap-series"]');
      expect(row.text()).toContain('Dune');
      expect(row.text()).toContain('4 of 6 owned');
      expect(page.findAll('[data-test="gap-missing"]').map((pill) => pill.text())).toEqual(['#2', '#6']);
      expect(page.find('[data-test="no-matches"]').exists()).toBe(false);
      expect(page.find('[data-test="book-hits"]').exists()).toBe(false);
    });

    it('says when there are no gaps', async () => {
      vi.mocked(catalogStore.getSeriesGaps).mockResolvedValue([]);
      const page = await mountPage();

      await openGaps(page);

      expect(page.get('[data-test="no-gaps"]').text()).toBe('No gaps in series with a known length.');
    });

    it('shows a problem when the gaps cannot be read', async () => {
      vi.mocked(catalogStore.getSeriesGaps).mockRejectedValue(new Error('disk full'));
      const page = await mountPage();

      await openGaps(page);

      expect(page.get('[data-test="search-problem"]').text()).toContain('disk full');
      expect(page.find('[data-test="no-gaps"]').exists()).toBe(false);
    });

    it('reloads the gaps after a refresh', async () => {
      vi.mocked(catalogStore.getSeriesGaps).mockResolvedValueOnce([dune]).mockResolvedValueOnce([]);
      const page = await mountPage();
      await openGaps(page);
      vi.mocked(catalogStore.refreshCatalog).mockResolvedValue({ ...cached, version: 'def' });

      await page.get('[data-test="refresh"]').trigger('click');
      await flushPromises();

      expect(catalogStore.getSeriesGaps).toHaveBeenCalledTimes(2);
      expect(page.find('[data-test="no-gaps"]').exists()).toBe(true);
    });
  });

  it('shows the error and keeps the cached numbers when a refresh fails', async () => {
    vi.mocked(catalogStore.refreshCatalog).mockRejectedValue(new Error('The server answered 500.'));
    const page = await mountPage();

    expect(page.get('[data-test="refresh-error"]').text()).toContain('The server answered 500.');
    expect(page.get('[data-test="book-count"]').text()).toContain('1234');
  });
});
