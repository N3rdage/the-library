import { describe, expect, it } from 'vitest';
import { mount } from '@vue/test-utils';
import { createPinia } from 'pinia';
import App from './App.vue';
import { createBookcaseRouter } from './router';
import { createBookcaseVuetify } from './theme/vuetify';

async function mountApp() {
  const router = createBookcaseRouter();
  await router.push('/');
  const app = mount(App, {
    attachTo: document.body,
    global: { plugins: [createPinia(), router, createBookcaseVuetify()] },
  });
  return { app, router };
}

describe('App', () => {
  it('lists only the Vue pages in the nav', async () => {
    const { app, router } = await mountApp();

    const links = app.findAll('[data-test="nav-link"]');

    expect(links.map((link) => link.text())).toEqual(['Home', 'Library', 'Add book', 'Bulk add', 'AI assistant', 'Bookshop', 'Series', 'Shelf order', 'Authors', 'Publishers', 'Genres', 'On loan', 'Wishlist', 'Duplicates', 'Tidy-up', 'Help']);
    expect(links[15]!.attributes('href')).toBe(router.resolve({ name: 'help' }).href);
    expect(router.resolve({ name: 'library' }).path).toBe('/library');
    expect(links[1]!.attributes('href')).toBe(router.resolve({ name: 'library' }).href);
    expect(router.resolve({ name: 'bulk-add' }).path).toBe('/books/bulk-add');
    expect(links[3]!.attributes('href')).toBe(router.resolve({ name: 'bulk-add' }).href);
    expect(router.resolve({ name: 'assistant' }).path).toBe('/assistant');
    expect(links[4]!.attributes('href')).toBe(router.resolve({ name: 'assistant' }).href);
    expect(router.resolve({ name: 'series' }).path).toBe('/series');
    expect(links[6]!.attributes('href')).toBe(router.resolve({ name: 'series' }).href);
    expect(router.resolve({ name: 'shelf-order' }).path).toBe('/shelf-order');
    expect(links[7]!.attributes('href')).toBe(router.resolve({ name: 'shelf-order' }).href);
    expect(router.resolve({ name: 'authors' }).path).toBe('/authors');
    expect(links[8]!.attributes('href')).toBe(router.resolve({ name: 'authors' }).href);
    expect(router.resolve({ name: 'publishers' }).path).toBe('/publishers');
    expect(links[9]!.attributes('href')).toBe(router.resolve({ name: 'publishers' }).href);
    expect(router.resolve({ name: 'genres' }).path).toBe('/genres');
    expect(links[10]!.attributes('href')).toBe(router.resolve({ name: 'genres' }).href);
    expect(router.resolve({ name: 'loans' }).path).toBe('/loans');
    expect(links[11]!.attributes('href')).toBe(router.resolve({ name: 'loans' }).href);
    expect(router.resolve({ name: 'wishlist' }).path).toBe('/wishlist');
    expect(links[12]!.attributes('href')).toBe(router.resolve({ name: 'wishlist' }).href);
    expect(router.resolve({ name: 'duplicates' }).path).toBe('/duplicates');
    expect(links[13]!.attributes('href')).toBe(router.resolve({ name: 'duplicates' }).href);
    app.unmount();
  });

  it('has one plain link out to Bookcase (legacy), marked as leaving the app', async () => {
    const { app } = await mountApp();

    const link = app.get('[data-test="classic-link"]');

    expect(link.text()).toBe('Bookcase (legacy)');
    expect(link.attributes('href')).toBe('/legacy/');
    expect(link.attributes('aria-label')).toBe('Bookcase (legacy), leaves this app');
    expect(link.find('.v-icon').exists()).toBe(true);
    app.unmount();
  });

  it('opens the menu drawer from the menu button', async () => {
    const { app } = await mountApp();
    expect(app.find('.v-navigation-drawer--active').exists()).toBe(false);

    await app.get('[data-test="menu"]').trigger('click');

    expect(app.find('.v-navigation-drawer--active').exists()).toBe(true);
    expect(app.findAll('[data-test="drawer-link"]')).toHaveLength(16);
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
