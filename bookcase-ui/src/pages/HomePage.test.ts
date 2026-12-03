import { beforeEach, describe, expect, it } from 'vitest';
import { mount } from '@vue/test-utils';
import type { VBtn } from 'vuetify/components';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import HomePage from './HomePage.vue';
import { useSessionStore, type SessionState } from '../stores/session';
import { createBookcaseVuetify } from '../theme/vuetify';

let pinia: Pinia;

function mountWith(state: SessionState) {
  const session = useSessionStore();
  session.state = state;
  return mount(HomePage, {
    global: { plugins: [pinia, createBookcaseVuetify()], stubs: { RouterLink: true } },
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

  it('links to the add book page', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    expect(page.findComponent<typeof VBtn>('[data-test="add-book"]').props('to')).toEqual({ name: 'add' });
  });

  it('links back to the Blazor app at /', () => {
    const page = mountWith({ status: 'ready', user: { kind: 'local-development' } });

    expect(page.get('[data-test="back-to-bookcase"]').attributes('href')).toBe('/');
  });
});
