import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import HelpButton from './HelpButton.vue';
import { mdiHelpCircleOutline } from '../theme/icons';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function mountHelp(props: { title: string; label?: string }) {
  return mount(HelpButton, { props, global: { plugins: [createBookcaseVuetify()] } });
}

describe('HelpButton', () => {
  it('is an icon button with the help icon, not a bare "?"', () => {
    const button = mountHelp({ title: 'Help: adding a book' });

    expect(button.classes()).toContain('v-btn--icon');
    expect(button.text()).not.toContain('?');
    expect(button.find('path').attributes('d')).toBe(mdiHelpCircleOutline);
  });

  it('is named "Help" and titled with what it explains', () => {
    const button = mountHelp({ title: 'Help: bulk add' });

    expect(button.attributes('aria-label')).toBe('Help');
    expect(button.attributes('title')).toBe('Help: bulk add');
    expect(button.attributes('data-test')).toBe('help');
  });

  it('takes a fuller accessible name where the place needs one', () => {
    const button = mountHelp({ title: 'Help: series order', label: 'Help: series order' });

    expect(button.attributes('aria-label')).toBe('Help: series order');
  });

  it('emits click when pressed', async () => {
    const button = mountHelp({ title: 'Help' });

    await button.trigger('click');

    expect(button.emitted('click')).toHaveLength(1);
  });
});
