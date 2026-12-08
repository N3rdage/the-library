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

// A typography class the stylesheets do not define does nothing, so the text
// silently takes its parent's size (Vuetify 4 dropped the Vuetify 3 names such
// as text-body-2 and text-caption). This checks every typography-shaped text-*
// class in the .vue sources, responsive infixes included, against the CSS the
// app loads: Vuetify's styles and the theme's own base.css.
// 'vuetify/styles' resolves to this file.
const stylesheetFiles = {
  ...import.meta.glob<string>('/node_modules/vuetify/lib/styles/main.css', { query: '?raw', import: 'default', eager: true }),
  ...import.meta.glob<string>('./base.css', { query: '?raw', import: 'default', eager: true }),
};
const stylesheets = Object.values(stylesheetFiles).join('\n');
const typography =
  /\btext-(?:(?:sm|md|lg|xl|xxl)-)?(?:h[1-6]|body-[a-z0-9]+|caption|overline|button|subtitle-[a-z0-9]+|display-[a-z]+|headline-[a-z]+|title-[a-z]+|label-[a-z]+)(?![\w-])/g;

describe('typography classes', () => {
  it('recognise a Vuetify 3 name the stylesheets lack', () => {
    // Both stylesheets were read, or the check below would pass vacuously.
    expect(Object.keys(stylesheetFiles)).toHaveLength(2);
    expect(Object.values(stylesheetFiles).every((css) => css.length > 0)).toBe(true);
    expect(stylesheets).toContain('.text-body-medium');
    expect(stylesheets).not.toContain('.text-body-2');
  });

  it('are all defined by the stylesheets the app loads', () => {
    const missing: string[] = [];
    for (const [path, source] of Object.entries(sources)) {
      for (const match of source.matchAll(typography)) {
        const entry = `${match[0]} in ${path.replace(/^\.\.\//, 'src/')}`;
        if (!stylesheets.includes(`.${match[0]} `) && !stylesheets.includes(`.${match[0]},`) && !missing.includes(entry)) {
          missing.push(entry);
        }
      }
    }

    expect(missing, `Use a Vuetify 4 typography class (text-body-medium, text-title-large, ...):\n${missing.join('\n')}`).toEqual([]);
  });
});

