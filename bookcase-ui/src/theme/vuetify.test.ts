import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, mount } from '@vue/test-utils';
import { createApp, defineComponent, nextTick } from 'vue';
import { createBookcaseVuetify, formPageDefaults } from './vuetify';

enableAutoUnmount(afterEach);

// jsdom does not compute Vuetify's CSS, so the cards' variant and elevation
// classes stand for how they look.
function mountWith(template: string) {
  vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
  const Host = defineComponent({ setup: () => ({ formPageDefaults }), template });
  return mount(Host, { global: { plugins: [createBookcaseVuetify()] }, attachTo: document.body });
}

function card(name: string) {
  return document.body.querySelector(`[data-test="${name}"]`)?.classList;
}

describe('card defaults', () => {
  it('make a page card a raised panel, as the Blazor display pages', () => {
    mountWith('<v-card data-test="panel">Text</v-card>');

    expect(card('panel')).toContain('v-card--variant-elevated');
    expect(card('panel')).toContain('elevation-1');
  });

  it('outline a card inside a panel', () => {
    mountWith('<v-card><v-card data-test="inner"><v-card data-test="nested">Row</v-card></v-card></v-card>');

    for (const name of ['inner', 'nested']) {
      expect(card(name)).toContain('v-card--variant-outlined');
      expect(card(name)).not.toContain('elevation-1');
    }
  });

  it('outline every card on a form page', () => {
    mountWith(`
      <v-defaults-provider :defaults="formPageDefaults">
        <v-card data-test="section"><v-card data-test="row">Row</v-card></v-card>
      </v-defaults-provider>`);

    for (const name of ['section', 'row']) {
      expect(card(name)).toContain('v-card--variant-outlined');
      expect(card(name)).not.toContain('v-card--variant-elevated');
    }
  });

  it('keep a dialog on a form page a solid surface card', async () => {
    mountWith(`
      <v-defaults-provider :defaults="formPageDefaults">
        <v-dialog :model-value="true" attach="body">
          <v-card data-test="dialog">Text</v-card>
        </v-dialog>
      </v-defaults-provider>`);
    await nextTick();

    expect(card('dialog')).toContain('v-card--variant-flat');
    expect(card('dialog')).toContain('bg-surface');
  });
});

// Vuetify components are registered one by one, so a page using a v-* tag the
// theme lacks renders a raw unknown element (Vue only warns). This reads every
// .vue source and checks each opening v-* tag (directives such as v-if are
// attributes, not tags, so they do not match).
const sources = import.meta.glob<string>('../**/*.vue', { query: '?raw', import: 'default', eager: true });

describe('component registrations', () => {
  it('cover every v-* tag the pages use', () => {
    // A glob that matched nothing would pass vacuously.
    expect(Object.keys(sources)).toContain('../pages/SeriesBooksCard.vue');
    const app = createApp(() => null);
    app.use(createBookcaseVuetify());
    const missing: string[] = [];
    for (const [path, source] of Object.entries(sources)) {
      const template = /<template[^>]*>[\s\S]*<\/template>/.exec(source)?.[0] ?? '';
      for (const match of template.matchAll(/<(v-[a-z0-9-]+)/g)) {
        const tag = match[1] ?? '';
        const name = tag.split('-').map((part) => part.charAt(0).toUpperCase() + part.slice(1)).join('');
        const entry = `${name} (<${tag}>) in ${path.replace(/^\.\.\//, 'src/')}`;
        if (!app.component(name) && !missing.includes(entry)) missing.push(entry);
      }
    }

    expect(missing, `Register these in src/theme/vuetify.ts:\n${missing.join('\n')}`).toEqual([]);
  });
});

