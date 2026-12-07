import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import RowAction from './RowAction.vue';
import { mdiPencil } from '../theme/icons';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function mountAction(props: { icon: string; color?: string }, attrs: Record<string, unknown> = {}) {
  return mount(RowAction, {
    props,
    attrs,
    slots: { default: 'Edit' },
    global: { plugins: [createBookcaseVuetify()] },
  });
}

describe('RowAction', () => {
  it('is a small text button with its label and the icon before it', () => {
    const action = mountAction({ icon: mdiPencil });

    expect(action.text()).toBe('Edit');
    expect(action.classes()).toEqual(expect.arrayContaining(['v-btn--size-small', 'v-btn--variant-text', 'row-action']));
    expect(action.find('.v-btn__prepend path').attributes('d')).toBe(mdiPencil);
  });

  it('is no longer the extra-small size that was hard to tap', () => {
    const action = mountAction({ icon: mdiPencil });

    expect(action.classes()).not.toContain('v-btn--size-x-small');
  });

  it('takes its colour', () => {
    const action = mountAction({ icon: mdiPencil, color: 'error' });

    expect(action.classes()).toContain('text-error');
  });

  it('passes the caller\'s attributes and click to the button', async () => {
    const onClick = vi.fn();
    const action = mountAction({ icon: mdiPencil }, { 'data-test': 'edit-copy', 'aria-label': 'Edit copy 1', onClick });

    expect(action.attributes('data-test')).toBe('edit-copy');
    expect(action.attributes('aria-label')).toBe('Edit copy 1');
    await action.trigger('click');
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('is disabled when asked', () => {
    const action = mountAction({ icon: mdiPencil }, { disabled: true });

    expect(action.attributes('disabled')).toBeDefined();
  });
});
