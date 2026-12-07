import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import PrivacyPage from './PrivacyPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

describe('PrivacyPage', () => {
  it('shows the heading and the placeholder text', () => {
    const page = mount(PrivacyPage, { global: { plugins: [createBookcaseVuetify()] } });

    expect(page.get('h1').text()).toBe('Privacy Policy');
    expect(page.get('p').text()).toBe('Use this space to describe your privacy policy.');
  });
});
