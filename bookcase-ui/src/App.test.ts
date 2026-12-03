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
  it('links to Home, Add book, Bookshop and back to the Blazor app', async () => {
    const { app } = await mountApp();

    const links = app.findAll('[data-test="nav-link"]');

    expect(links.map((link) => link.text())).toEqual(['Home', 'Add book', 'Bookshop', 'Back to Bookcase']);
    expect(links[3]!.attributes('href')).toBe('/');
    app.unmount();
  });

  it('opens the menu drawer from the menu button', async () => {
    const { app } = await mountApp();
    expect(app.find('.v-navigation-drawer--active').exists()).toBe(false);

    await app.get('[data-test="menu"]').trigger('click');

    expect(app.find('.v-navigation-drawer--active').exists()).toBe(true);
    expect(app.findAll('[data-test="drawer-link"]')).toHaveLength(4);
    app.unmount();
  });

  it('has a skip link that moves focus to the main content', async () => {
    const { app } = await mountApp();

    await app.get('[data-test="skip-link"]').trigger('click');

    expect(document.activeElement?.id).toBe('main-content');
    app.unmount();
  });
});
