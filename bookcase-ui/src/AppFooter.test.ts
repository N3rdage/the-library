import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AppFooter from './AppFooter.vue';
import type { ApiClient } from './api/client';
import { createBookcaseVuetify } from './theme/vuetify';

enableAutoUnmount(afterEach);

async function mountWith(get: ReturnType<typeof vi.fn>) {
  const footer = mount(AppFooter, {
    props: { client: { GET: get } as unknown as ApiClient },
    global: { plugins: [createBookcaseVuetify()] },
  });
  await flushPromises();
  return footer;
}

describe('AppFooter', () => {
  it('links Privacy and Help into the classic pages and shows the version as a commit link', async () => {
    const footer = await mountWith(vi.fn().mockResolvedValue({
      data: { shortSha: 'abc1234', commitUrl: 'https://github.com/N3rdage/the-library/commit/abc1234def' },
      response: new Response(null, { status: 200 }),
    }));

    expect(footer.text()).toContain('© 2026 - Bookcase');
    expect(footer.get('[data-test="footer-privacy"]').attributes('href')).toBe('/privacy');
    expect(footer.get('[data-test="footer-help"]').attributes('href')).toBe('/help');
    const version = footer.get('[data-test="footer-version"]');
    expect(version.text()).toBe('- Version: abc1234');
    const link = version.get('a');
    expect(link.attributes('href')).toBe('https://github.com/N3rdage/the-library/commit/abc1234def');
    expect(link.attributes('rel')).toBe('noopener noreferrer');
  });

  it('shows no version when the build has no commit SHA', async () => {
    const footer = await mountWith(vi.fn().mockResolvedValue({
      data: { shortSha: null, commitUrl: null },
      response: new Response(null, { status: 200 }),
    }));

    expect(footer.find('[data-test="footer-version"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-help"]').exists()).toBe(true);
  });

  it('keeps Privacy and Help when the build cannot be read', async () => {
    const footer = await mountWith(vi.fn().mockRejectedValue(new Error('offline')));

    expect(footer.find('[data-test="footer-version"]').exists()).toBe(false);
    expect(footer.find('[data-test="footer-privacy"]').exists()).toBe(true);
  });
});
