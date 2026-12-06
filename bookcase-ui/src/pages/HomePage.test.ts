import { beforeEach, describe, expect, it } from 'vitest';
import { mount, RouterLinkStub } from '@vue/test-utils';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import HomePage from './HomePage.vue';
import type { ApiClient } from '../api/client';
import { classicLinks } from './classicLinks';
import { useSessionStore, type SessionState } from '../stores/session';
import { createBookcaseVuetify } from '../theme/vuetify';

let pinia: Pinia;

// The dashboard's request never answers: these tests are about the rest of the page.
const quietClient = { GET: () => new Promise(() => {}) } as unknown as ApiClient;

function mountWith(state: SessionState) {
  const session = useSessionStore();
  session.state = state;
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

  it('says who is signed in', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'signed-in', name: 'Drew' } });

    expect(page.get('[data-test="session-user"]').text()).toBe('Signed in as Drew');
  });

  it('shows the local development state without an error', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    expect(page.get('[data-test="session-local"]').text()).toContain('Local development');
    expect(page.find('[data-test="session-failed"]').exists()).toBe(false);
  });

  it('shows the error when the user could not be read', () => {
    const page = mountWith({ status: 'failed', message: '/.auth/me answered 500.' });

    expect(page.get('[data-test="session-failed"]').text()).toContain('/.auth/me answered 500.');
  });

  it('links to the Vue pages by route name', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    const tos = page.findAllComponents(RouterLinkStub).map((link) => link.props('to'));

    expect(tos).toEqual([{ name: 'library' }, { name: 'add' }, { name: 'bulk-add' }, { name: 'bookshop' }, { name: 'series' }, { name: 'authors' }, { name: 'loans' }, { name: 'wishlist' }]);
  });

  it('lists the pages still in the classic Bookcase with plain links', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    expect(page.get('#classic-heading').text()).toBe('Still in the classic Bookcase');
    const links = page.findAll('[data-test="classic-link"]');
    expect(links.map((l) => l.attributes('href'))).toEqual(classicLinks.map((l) => l.href));
    expect(links.map((l) => l.attributes('href'))).toContain('/shelf-order');
    expect(links.map((l) => l.attributes('href'))).not.toContain('/books/bulk-add');
    expect(links.map((l) => l.attributes('href'))).not.toContain('/wishlist');
    expect(links.map((l) => l.attributes('href'))).not.toContain('/series');
    expect(links.map((l) => l.attributes('href'))).not.toContain('/loans');
    expect(links.map((l) => l.attributes('href'))).not.toContain('/authors');
    expect(links[0]!.attributes('aria-label')).toBe('Shelf order (classic, leaves this app)');
    expect(links[0]!.find('.v-icon').exists()).toBe(true);
  });

  it('no longer has the back-to-bookcase button', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    expect(page.find('[data-test="back-to-bookcase"]').exists()).toBe(false);
  });
});
