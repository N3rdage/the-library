import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import { createMemoryHistory } from 'vue-router';
import NotFoundPage from './NotFoundPage.vue';
import { createBookcaseRouter } from '../router';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

describe('NotFoundPage', () => {
  it('uses the classic wording and offers Home and Library', () => {
    const page = mount(NotFoundPage, {
      global: { plugins: [createBookcaseVuetify(), createBookcaseRouter(createMemoryHistory())] },
    });

    expect(page.get('h1').text()).toBe('Looks like that page wandered off the shelf');
    expect(page.get('[data-test="not-found-text"]').text()).toContain("We couldn't find the page you were looking for.");
    expect(page.get('[data-test="not-found-text"]').text()).not.toContain('not in the new Bookcase');
    expect(page.get('[data-test="home"]').attributes('href')).toBe('/');
    expect(page.get('[data-test="library"]').attributes('href')).toBe('/library');
  });
});
