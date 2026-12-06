import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import { defineComponent, nextTick, ref } from 'vue';
import DialogTitle from './DialogTitle.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);
// A dialog opened with the real Vuetify the app builds, so its defaults apply.
// jsdom has no visualViewport, which the overlay reads when it opens.
const Host = defineComponent({
  components: { DialogTitle },
  setup() {
    const open = ref(true);
    const busy = ref(false);
    return { open, busy };
  },
  template: `
    <v-dialog v-model="open" :persistent="busy" attach="body">
      <v-card data-test="card">
        <DialogTitle :disabled="busy" @close="open = false">Title</DialogTitle>
        <v-card data-test="inner-card"><v-card data-test="nested-card">Row</v-card></v-card>
      </v-card>
    </v-dialog>`,
});

function openDialog() {
  vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
  return mount(Host, { global: { plugins: [createBookcaseVuetify()] }, attachTo: document.body });
}

describe('dialog cards', () => {
  // jsdom does not compute Vuetify's CSS, so the transparent background of an
  // outlined card cannot be measured here; the card's variant and colour
  // classes decide it, and a solid card carries bg-surface.
  it('are a solid surface-coloured card, not the outlined one pages use', async () => {
    openDialog();
    await nextTick();

    const card = document.body.querySelector('[data-test="card"]');
    expect(card?.classList).toContain('bg-surface');
    expect(card?.classList).toContain('v-card--variant-flat');
    expect(card?.classList).not.toContain('v-card--variant-outlined');
  });

  // Add multiple works has a section card holding a card per row.
  it('leave cards inside the dialog outlined, as on a page', async () => {
    openDialog();
    await nextTick();

    for (const selector of ['[data-test="inner-card"]', '[data-test="nested-card"]']) {
      const card = document.body.querySelector(selector);
      expect(card?.classList).toContain('v-card--variant-outlined');
      expect(card?.classList).not.toContain('bg-surface');
    }
  });
});

describe('DialogTitle', () => {
  it('shows the title and a labelled close button that closes the dialog', async () => {
    const page = openDialog();
    await nextTick();

    const close = document.body.querySelector<HTMLButtonElement>('[aria-label="Close"]');
    expect(document.body.textContent).toContain('Title');
    expect(close).not.toBeNull();

    close?.click();
    await nextTick();
    expect((page.vm as unknown as { open: boolean }).open).toBe(false);
  });

  it('has a disabled close button while the dialog is busy', async () => {
    const page = openDialog();
    (page.vm as unknown as { busy: boolean }).busy = true;
    await nextTick();

    expect(document.body.querySelector<HTMLButtonElement>('[aria-label="Close"]')?.disabled).toBe(true);
  });
});
