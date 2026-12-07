import { afterEach, describe, expect, it } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory } from 'vue-router';
import HelpPage from './HelpPage.vue';
import { helpSurfaces } from './help';
import { createBookcaseRouter } from '../router';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

async function mountPage() {
  const router = createBookcaseRouter(createMemoryHistory('/app/'));
  await router.push('/help');
  const page = mount(HelpPage, { global: { plugins: [router, createBookcaseVuetify()] } });
  await flushPromises();
  return { page, router };
}

describe('HelpPage', () => {
  it('has the heading structure and the intro', async () => {
    const { page } = await mountPage();

    expect(page.get('h1').text()).toBe('Help');
    expect(page.findAll('h2').map((h) => h.text())).toEqual(['Where things are', 'Key concepts']);
    expect(page.text()).toContain('This page tells you where things are and what the main ideas mean.');
  });

  it('links the manual from the intro and the concepts with no space inside the link', async () => {
    const { page } = await mountPage();

    expect(page.get('[data-test="intro-manual-link"]').element.textContent).toBe('manual');
    expect(page.get('[data-test="concepts-manual-link"]').element.textContent).toBe('manual');
    expect(page.text()).toContain('read the manual.');
  });

  it('lists every surface with a Vue link and a manual More link', async () => {
    const { page, router } = await mountPage();

    const rows = page.findAll('#help-surfaces tr');
    expect(rows).toHaveLength(17);
    const links = page.findAll('[data-test="surface-link"]');
    expect(links[1]!.attributes('href')).toBe(router.resolve({ name: 'library' }).href);
    expect(links[10]!.attributes('href')).toBe(router.resolve({ name: 'loans' }).href);
    const more = page.findAll('[data-test="more-link"]');
    expect(more[2]!.attributes('href')).toBe(router.resolve({ name: 'manual', hash: '#add-book' }).href);
    expect(more[16]!.attributes('href')).toBe(router.resolve({ name: 'manual', hash: `#${helpSurfaces[16]!.manualId}` }).href);
    expect(rows[0]!.text()).toContain('A summary of your library');
  });

  it('lists the ten key concepts and links the manual section', async () => {
    const { page, router } = await mountPage();

    expect(page.findAll('#help-concepts li')).toHaveLength(10);
    expect(page.get('#help-concepts li').text()).toBe('Book. The physical thing on your shelf: one volume, with your reading state, cover, tags and place in a series.');
    const hrefs = page.findAll('a').map((a) => a.attributes('href'));
    expect(hrefs).toContain(router.resolve({ name: 'manual', hash: '#key-concepts' }).href);
  });
});
