import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import StatusChip from './StatusChip.vue';
import { bookStatusColors } from './bookStatusColors';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function mountChip(props: { color?: string; outlined?: boolean }) {
  return mount(StatusChip, { props, slots: { default: 'Read' }, global: { plugins: [createBookcaseVuetify()] } });
}

describe('StatusChip', () => {
  it('is a small chip, solid in its colour, as Blazor fills its status chips', () => {
    const chip = mountChip({ color: 'success' });

    expect(chip.text()).toBe('Read');
    expect(chip.classes()).toContain('v-chip--variant-flat');
    expect(chip.classes()).toContain('v-chip--size-small');
    expect(chip.classes()).toContain('bg-success');
  });

  it('draws the default colour as a solid neutral chip', () => {
    const chip = mountChip({ color: 'default' });

    expect(chip.classes()).toContain('v-chip--variant-flat');
    expect(chip.classes()).toContain('status-chip--neutral');
    expect(chip.classes().some((name) => name.startsWith('bg-'))).toBe(false);
  });

  it('draws an outlined chip without its colour', () => {
    const chip = mountChip({ color: 'success', outlined: true });

    expect(chip.classes()).toContain('v-chip--variant-outlined');
    expect(chip.classes()).not.toContain('bg-success');
    expect(chip.classes()).not.toContain('text-success');
    expect(chip.classes()).not.toContain('status-chip--neutral');
  });

  it('colours the book statuses as the Blazor Library does', () => {
    expect(bookStatusColors).toEqual({ Unread: 'default', Reading: 'primary', Read: 'success', Reference: 'tertiary' });
  });
});
