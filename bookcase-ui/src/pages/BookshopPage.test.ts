import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { flushPromises, mount } from '@vue/test-utils';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import BookshopPage from './BookshopPage.vue';
import * as catalogStore from '../catalog/catalogStore';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../catalog/catalogStore', () => ({
  getCatalogMeta: vi.fn(),
  refreshCatalog: vi.fn(),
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
  const page = mount(BookshopPage, { global: { plugins: [pinia, createBookcaseVuetify()] } });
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

  it('shows the error and keeps the cached numbers when a refresh fails', async () => {
    vi.mocked(catalogStore.refreshCatalog).mockRejectedValue(new Error('The server answered 500.'));
    const page = await mountPage();

    expect(page.get('[data-test="refresh-error"]').text()).toContain('The server answered 500.');
    expect(page.get('[data-test="book-count"]').text()).toContain('1234');
  });
});
