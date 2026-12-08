import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AppFooter from './AppFooter.vue';
import type { ApiClient } from './api/client';
import { createPinia, setActivePinia } from 'pinia';
import { useSessionStore, type SessionState } from './stores/session';
import { createBookcaseRouter } from './router';
import { createBookcaseVuetify } from './theme/vuetify';
import { createMemoryHistory } from 'vue-router';

enableAutoUnmount(afterEach);

async function mountWith(get: ReturnType<typeof vi.fn>, state: SessionState = { status: 'loading' }) {
  const router = createBookcaseRouter(createMemoryHistory('/app/'));
  await router.push('/');
  const pinia = createPinia();
  setActivePinia(pinia);
  useSessionStore().state = state;
  const footer = mount(AppFooter, {
    props: { client: { GET: get } as unknown as ApiClient },
    global: { plugins: [pinia, router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { footer, router };
}

describe('AppFooter', () => {
  it('links Privacy and Help to the in-app pages and shows the version as a commit link', async () => {
    const { footer, router } = await mountWith(vi.fn().mockResolvedValue({
      data: { shortSha: 'abc1234', commitUrl: 'https://github.com/N3rdage/the-library/commit/abc1234def' },
      response: new Response(null, { status: 200 }),
    }));

    expect(footer.text()).toContain('© 2026 - Bookcase');
    expect(footer.get('[data-test="footer-privacy"]').attributes('href')).toBe(router.resolve({ name: 'privacy' }).href);
    expect(footer.get('[data-test="footer-help"]').attributes('href')).toBe(router.resolve({ name: 'help' }).href);
    const version = footer.get('[data-test="footer-version"]');
    expect(version.text()).toBe('- Version: abc1234');
    const link = version.get('a');
    expect(link.attributes('href')).toBe('https://github.com/N3rdage/the-library/commit/abc1234def');
    expect(link.attributes('rel')).toBe('noopener noreferrer');
  });

  it('shows no version when the build has no commit SHA', async () => {
    const { footer } = await mountWith(vi.fn().mockResolvedValue({
      data: { shortSha: null, commitUrl: null },
      response: new Response(null, { status: 200 }),
    }));

    expect(footer.find('[data-test="footer-version"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-help"]').exists()).toBe(true);
  });

  it('says who is signed in', async () => {
    const { footer } = await mountWith(vi.fn().mockRejectedValue(new Error('offline')), { status: 'ready', user: { kind: 'signed-in', name: 'Drew' } });

    expect(footer.get('[data-test="footer-user"]').text()).toBe('- Signed in as Drew');
  });

  it('says local development when there is no sign-in in front of the app', async () => {
    const { footer } = await mountWith(vi.fn().mockRejectedValue(new Error('offline')), { status: 'ready', user: { kind: 'local-development' } });

    expect(footer.get('[data-test="footer-local"]').text()).toBe('- Local development');
    expect(footer.find('[data-test="footer-user"]').exists()).toBe(false);
  });

  it('shows no sign-in segment while the user is loading', async () => {
    const { footer } = await mountWith(vi.fn().mockRejectedValue(new Error('offline')));

    expect(footer.find('[data-test="footer-user"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-local"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-session-failed"]').exists()).toBe(false);
  });

  it('flags a failed sign-in check and keeps the reason in the title', async () => {
    const { footer } = await mountWith(vi.fn().mockRejectedValue(new Error('offline')), { status: 'failed', message: '/.auth/me answered 500.' });

    const failed = footer.get('[data-test="footer-session-failed"]');
    expect(failed.text()).toBe('- Sign-in check failed');
    expect(failed.attributes('title')).toBe('/.auth/me answered 500.');
  });

  it('keeps Privacy and Help when the build cannot be read', async () => {
    const { footer } = await mountWith(vi.fn().mockRejectedValue(new Error('offline')));

    expect(footer.find('[data-test="footer-version"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-privacy"]').exists()).toBe(true);
  });
});
