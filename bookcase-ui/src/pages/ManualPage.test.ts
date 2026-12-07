import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory } from 'vue-router';
import ManualPage from './ManualPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseRouter } from '../router';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const doc = {
  html: '<h2 id="intro">Intro</h2><p>Hello <a href="manual#intro">there</a></p>',
  headings: [{ text: 'Intro', id: 'intro' }],
};

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

async function mountPage(GET: ReturnType<typeof vi.fn>, path = '/manual') {
  const router = createBookcaseRouter(createMemoryHistory('/app/'));
  await router.push(path);
  const page = mount(ManualPage, {
    attachTo: document.body,
    props: { client: { GET } as unknown as ApiClient, document: 'user-guide' },
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return { page, router };
}

describe('ManualPage', () => {
  it('asks for its document and renders the html in the article', async () => {
    const GET = vi.fn().mockResolvedValue(answer(200, doc));

    const { page } = await mountPage(GET);

    expect(GET).toHaveBeenCalledWith('/api/documents/{name}', { params: { path: { name: 'user-guide' } } });
    expect(page.get('article.markdown-document h2#intro').text()).toBe('Intro');
    expect(page.get('article a').attributes('href')).toBe('manual#intro');
  });

  it('shows a Contents list linking to the headings on the same route', async () => {
    const { page, router } = await mountPage(vi.fn().mockResolvedValue(answer(200, doc)));

    expect(page.get('#document-toc').text()).toContain('Contents');
    const link = page.get('[data-test="toc-link"]');
    expect(link.text()).toBe('Intro');
    expect(link.attributes('href')).toBe(router.resolve({ name: 'manual', hash: '#intro' }).href);
    await link.trigger('click');
    await flushPromises();
    expect(router.currentRoute.value.hash).toBe('#intro');
  });

  it('shows no Contents list when there are no headings', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(200, { ...doc, headings: [] })));

    expect(page.find('#document-toc').exists()).toBe(false);
    expect(page.find('article.markdown-document').exists()).toBe(true);
  });

  it('scrolls to the anchor in the address once the document has loaded', async () => {
    const original = Object.getOwnPropertyDescriptor(window.HTMLElement.prototype, 'scrollIntoView');
    const scrollIntoView = vi.fn();
    window.HTMLElement.prototype.scrollIntoView = scrollIntoView;
    try {
      await mountPage(vi.fn().mockResolvedValue(answer(200, doc)), '/manual#intro');

      expect(scrollIntoView).toHaveBeenCalledTimes(1);
    } finally {
      if (original) Object.defineProperty(window.HTMLElement.prototype, 'scrollIntoView', original);
      else delete (window.HTMLElement.prototype as Partial<HTMLElement>).scrollIntoView;
    }
  });

  it('loads the other document when the route goes from /manual to /style', async () => {
    const styleDoc = { html: '<h2 id="colour">Colour</h2>', headings: [{ text: 'Colour', id: 'colour' }] };
    const GET = vi.fn().mockImplementation((_path: string, options: { params: { path: { name: string } } }) =>
      Promise.resolve(answer(200, options.params.path.name === 'style-guide' ? styleDoc : doc)));
    const router = createBookcaseRouter(createMemoryHistory('/app/'));
    await router.push('/manual');
    const page = mount(
      {
        template: '<router-view v-slot="slot"><component :is="slot.Component" :client="client" /></router-view>',
        data: () => ({ client: { GET } as unknown as ApiClient }),
      },
      { global: { plugins: [router, createBookcaseVuetify()] } },
    );
    await flushPromises();
    expect(page.get('article.markdown-document').html()).toContain('Intro');

    await router.push('/style');
    await flushPromises();

    expect(GET).toHaveBeenCalledTimes(2);
    expect(GET).toHaveBeenLastCalledWith('/api/documents/{name}', { params: { path: { name: 'style-guide' } } });
    expect(page.get('article.markdown-document').html()).toContain('<h2 id="colour">Colour</h2>');
    expect(page.get('[data-test="toc-link"]').text()).toBe('Colour');
  });

  it('drops a late answer for the document it has moved away from', async () => {
    let answerManual: (value: unknown) => void = () => undefined;
    const GET = vi.fn()
      .mockReturnValueOnce(new Promise((resolve) => { answerManual = resolve; }))
      .mockResolvedValueOnce(answer(200, { html: '<h2 id="colour">Colour</h2>', headings: [] }));
    const { page } = await mountPage(GET);

    await page.setProps({ document: 'style-guide' });
    await flushPromises();
    answerManual(answer(200, doc));
    await flushPromises();

    expect(page.get('article.markdown-document').html()).toContain('Colour');
    expect(page.find('#document-toc').exists()).toBe(false);
  });

  it('says so on a 404', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(404, { title: 'Not found' })));

    expect(page.get('#document-not-found').text()).toBe('That document does not exist.');
    expect(page.find('article').exists()).toBe(false);
  });

  it('shows the problem text on another error', async () => {
    const { page } = await mountPage(vi.fn().mockResolvedValue(answer(500, { detail: 'Broke.' })));

    expect(page.get('[data-test="error"]').text()).toBe('Broke.');
  });

  it('shows a connection message when the request fails', async () => {
    const { page } = await mountPage(vi.fn().mockRejectedValue(new Error('offline')));

    expect(page.get('[data-test="error"]').text()).toContain('Check your connection');
  });
});
