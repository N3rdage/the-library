import 'fake-indexeddb/auto';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { createMemoryHistory, createRouter } from 'vue-router';
import AddBookPage from './AddBookPage.vue';
import { assistantDraftKey } from './addBookAssistant';
import { loadDraft } from '../drafts/draftStore';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

// jsdom has no visualViewport or ResizeObserver, which the sheet's overlay reads when it opens.
beforeAll(() => {
  vi.stubGlobal('visualViewport', Object.assign(new EventTarget(), { width: 800, height: 600, scale: 1 }));
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
});
afterAll(() => vi.unstubAllGlobals());

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function fakeClient(providers: string[], turn: unknown) {
  const GET = vi.fn((path: string) =>
    Promise.resolve(path === '/api/ai/providers' ? answer(200, { providers, defaultProvider: null }) : answer(200, [])),
  );
  const POST = vi.fn(() => Promise.resolve(turn));
  return { GET, POST, client: { GET, POST } as never };
}

async function mountPage(client: never) {
  const router = createRouter({ history: createMemoryHistory(), routes: [] });
  const page = mount(AddBookPage, {
    props: { client },
    attachTo: document.body,
    global: { plugins: [router, createBookcaseVuetify()] },
  });
  await flushPromises();
  return page;
}

describe('the Ask the assistant button', () => {
  it('is hidden when Anthropic is not an available provider', async () => {
    const page = await mountPage(fakeClient(['AzureOpenAI'], undefined).client);
    expect(page.find('[data-test="ask-assistant"]').exists()).toBe(false);
  });

  it('is hidden after the route answers 503', async () => {
    const page = await mountPage(fakeClient(['Anthropic'], answer(503, {})).client);
    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'hello';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();
    await vi.waitFor(() => expect(page.find('[data-test="ask-assistant"]').exists()).toBe(false));
  });

  it('opens the sheet, keeps the conversation, and fills the form only on Use these', async () => {
    const turn = answer(200, {
      reply: 'Is it the Ace paperback?',
      changes: [{ field: 'title', value: 'Dune', source: { kind: 'asked' } }],
      conversation: 'token-1',
    });
    const page = await mountPage(fakeClient(['Anthropic'], turn).client);
    await page.get('[data-test="ask-assistant"]').trigger('click');
    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-input"]')).not.toBeNull());
    const input = document.querySelector('[data-test="assistant-input"] textarea') as HTMLTextAreaElement;
    input.value = 'Dune';
    input.dispatchEvent(new Event('input'));
    await flushPromises();
    (document.querySelector('[data-test="assistant-send"]') as HTMLElement).click();

    await vi.waitFor(() => expect(document.querySelector('[data-test="assistant-change"]')).not.toBeNull());
    expect(document.querySelector('[data-test="assistant-source"]')?.textContent).toContain('you said');
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
    await vi.waitFor(async () => expect((await loadDraft<{ conversation: string }>(assistantDraftKey))?.value.conversation).toBe('token-1'));

    (document.querySelector('[data-test="assistant-use"]') as HTMLElement).click();
    await flushPromises();
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
    expect(page.get('[data-test="title"]').classes()).toContain('add__proposed');

    await page.get('[data-test="title"] input').setValue('Dune Messiah');
    expect(page.get('[data-test="title"]').classes()).not.toContain('add__proposed');
  });
});
