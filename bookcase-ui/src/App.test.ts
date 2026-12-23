import { describe, expect, it, vi } from 'vitest';
import { nextTick } from 'vue';
import { flushPromises, mount } from '@vue/test-utils';
import { createPinia } from 'pinia';
import App from './App.vue';
import { createBookcaseRouter } from './router';
import { createBookcaseVuetify } from './theme/vuetify';

// jsdom has no visualViewport or ResizeObserver, which the menu overlay reads when it opens.
vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });

async function mountApp() {
  const router = createBookcaseRouter();
  await router.push('/');
  const app = mount(App, {
    attachTo: document.body,
    global: { plugins: [createPinia(), router, createBookcaseVuetify()] },
  });
  return { app, router };
}

async function openMore(app: Awaited<ReturnType<typeof mountApp>>['app']) {
  await app.get('[data-test="nav-more"]').trigger('click');
  await flushPromises();
  await nextTick();
}

describe('App', () => {
  it('keeps the main pages inline in the bar', async () => {
    const { app, router } = await mountApp();

    const links = app.findAll('[data-test="nav-link"]');

    expect(links.map((link) => link.text())).toEqual(['Home', 'Library', 'Add book', 'Series', 'Authors', 'Wishlist']);
    ['home', 'library', 'add', 'series', 'authors', 'wishlist'].forEach((name, i) => {
      expect(links[i]!.attributes('href')).toBe(router.resolve({ name }).href);
    });
    app.unmount();
  });

  it('lists the other pages under More', async () => {
    const { app, router } = await mountApp();

    await openMore(app);

    const items = [...document.querySelectorAll('[data-test="nav-more-link"]')];
    expect(items.map((item) => item.textContent?.trim())).toEqual(['Bulk add', 'AI assistant', 'Bookshop', 'Shelf order', 'Publishers', 'Genres', 'On loan', 'Duplicates', 'Tidy-up', 'Collections', 'Help']);
    ['bulk-add', 'assistant', 'bookshop', 'shelf-order', 'publishers', 'genres', 'loans', 'duplicates', 'tidy', 'collection-recon', 'help'].forEach((name, i) => {
      expect(items[i]!.getAttribute('href')).toBe(router.resolve({ name }).href);
    });
    app.unmount();
  });

  it('has one plain link out to Bookcase (legacy) under More, marked as leaving the app', async () => {
    const { app } = await mountApp();

    await openMore(app);

    const link = document.querySelector('[data-test="classic-link"]')!;
    expect(link.textContent?.trim()).toBe('Bookcase (legacy)');
    expect(link.getAttribute('href')).toBe('/legacy/');
    expect(link.getAttribute('aria-label')).toBe('Bookcase (legacy), leaves this app');
    expect(link.querySelector('.v-icon')).not.toBeNull();
    app.unmount();
  });

  it('marks More active only on one of its pages', async () => {
    const { app, router } = await mountApp();
    expect(app.get('[data-test="nav-more"]').classes()).not.toContain('app__link--active');

    await router.push('/genres');
    await flushPromises();

    expect(app.get('[data-test="nav-more"]').classes()).toContain('app__link--active');
    app.unmount();
  });

  it('opens the menu drawer from the menu button', async () => {
    const { app } = await mountApp();
    expect(app.find('.v-navigation-drawer--active').exists()).toBe(false);

    await app.get('[data-test="menu"]').trigger('click');

    expect(app.find('.v-navigation-drawer--active').exists()).toBe(true);
    expect(app.findAll('[data-test="drawer-link"]')).toHaveLength(17);
    expect(app.get('[data-test="drawer-classic-link"]').attributes('href')).toBe('/legacy/');
    app.unmount();
  });

  it('has a skip link that moves focus to the main content', async () => {
    const { app } = await mountApp();

    await app.get('[data-test="skip-link"]').trigger('click');

    expect(document.activeElement?.id).toBe('main-content');
    app.unmount();
  });
});
