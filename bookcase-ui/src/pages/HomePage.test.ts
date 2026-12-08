import { beforeEach, describe, expect, it } from 'vitest';
import { mount, RouterLinkStub } from '@vue/test-utils';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import HomePage from './HomePage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

let pinia: Pinia;

// The dashboard's request never answers: these tests are about the hero.
const quietClient = { GET: () => new Promise(() => {}) } as unknown as ApiClient;

function mountPage() {
  return mount(HomePage, {
    props: { client: quietClient },
    global: { plugins: [pinia, createBookcaseVuetify()], stubs: { RouterLink: RouterLinkStub } },
  });
}

describe('HomePage', () => {
  beforeEach(() => {
    pinia = createPinia();
    setActivePinia(pinia);
  });

  it('welcomes the reader with the page title', () => {
    const page = mountPage();

    const heading = page.get('h1');
    expect(heading.text()).toBe('Welcome to your library');
    expect(heading.classes()).toContain('bc-page-title');
  });

  it('offers Add a book and Bookshop as the quick actions', () => {
    const page = mountPage();

    const add = page.get('[data-test="action-add"]');
    const bookshop = page.get('[data-test="action-bookshop"]');
    expect(add.text()).toBe('Add a book');
    expect(bookshop.text()).toBe('Bookshop');
    const tos = page.findAllComponents({ name: 'VBtn' }).map((button) => button.props('to'));
    expect(tos).toEqual([{ name: 'add' }, { name: 'bookshop' }]);
  });

  it('draws the library illustration as a labelled image', () => {
    const page = mountPage();

    expect(page.get('svg[role="img"]').attributes('aria-label')).toContain('library');
  });

  it('no longer shows the session card or the grid of pages', () => {
    const page = mountPage();

    expect(page.find('[data-test="session-user"]').exists()).toBe(false);
    expect(page.find('[data-test="session-loading"]').exists()).toBe(false);
    expect(page.find('.home__pages').exists()).toBe(false);
    expect(page.text()).not.toContain('Signed in as');
  });
});
