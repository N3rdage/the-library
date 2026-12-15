import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import IsbnScanDialog from './IsbnScanDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

describe('IsbnScanDialog', () => {
  it('scans into the short camera view', () => {
    const dialog = mount(IsbnScanDialog, {
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });

    expect(dialog.get('#isbn-scan-host').classes()).toContain('bc-camera');
  });
});
