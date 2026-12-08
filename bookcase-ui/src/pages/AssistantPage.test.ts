import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AssistantPage from './AssistantPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const advice = {
  verdict: 'Strong fit', suitabilityScore: 8, analysis: 'You like epics.', pros: ['Epic scope'], cons: ['Long'], similarInLibrary: ['Foundation'],
};
const suggestions = {
  summary: 'You read a lot of space opera.',
  recommendations: [
    { title: 'Hyperion', author: 'Dan Simmons', reasoning: 'Like Dune.', seriesContext: 'Book 1 of 4' },
    { title: 'Ubik', author: 'Philip K. Dick', reasoning: 'Odd.', seriesContext: null },
  ],
};

function serve(post: (path: string) => unknown = () => answer(200, advice), providers: string[] = ['Anthropic', 'AzureOpenAI']) {
  const GET = vi.fn((path: string) => {
    if (path === '/api/ai/providers') return Promise.resolve(answer(200, { providers, defaultProvider: providers[0] ?? null }));
    return Promise.resolve(answer(200, { lines: [{ provider: 'Anthropic', model: 'm', calls: 1, inputTokens: 10, outputTokens: 5, costUsd: 0.5 }] }));
  });
  const POST = vi.fn((path: string) => Promise.resolve(post(path)));
  return { GET, POST, client: { GET, POST } as unknown as ApiClient };
}

async function mountPage(client: ApiClient) {
  const page = mount(AssistantPage, { props: { client }, global: { plugins: [createBookcaseVuetify()] } });
  await flushPromises();
  return page;
}

type Page = Awaited<ReturnType<typeof mountPage>>;

async function advise(page: Page, text = 'Dune') {
  await page.get('[data-test="query"] input').setValue(text);
  await page.get('[data-test="advise"]').trigger('click');
  await flushPromises();
}

const usageCalls = (GET: ReturnType<typeof serve>['GET']) => GET.mock.calls.filter(([path]) => path === '/api/ai/usage').length;

describe('AssistantPage', () => {
  it('shows the title, the usage line and the provider picker', async () => {
    const page = await mountPage(serve().client);

    expect(page.get('h1').text()).toBe('AI Assistant');
    expect(page.get('[data-test="usage"]').text()).toBe('This month: 1 call, 10 in / 5 out tokens, about $0.50');
    expect(page.find('[data-test="provider"]').exists()).toBe(true);
  });

  it('lets every card header with a button wrap, so the button drops under its title on a phone', async () => {
    const page = await mountPage(serve().client);

    const headers = page.findAll('.v-card-title').filter((title) => title.find('button').exists());
    expect(headers.length).toBeGreaterThanOrEqual(3);
    for (const header of headers) expect(header.classes()).toContain('flex-wrap');
  });

  it('says no provider is configured, with no picker or calls chip, without providers', async () => {
    const page = await mountPage(serve(undefined, []).client);

    expect(page.find('[data-test="provider"]').exists()).toBe(false);
    expect(page.find('[data-test="calls"]').exists()).toBe(false);
    expect(page.get('[data-test="no-provider"]').text()).toBe('No AI provider configured');
  });

  it('offers the providers under their classic labels', async () => {
    const page = await mountPage(serve().client);

    expect(page.findComponent({ name: 'VSelect' }).props('items')).toEqual([
      { title: 'Anthropic (Claude)', value: 'Anthropic' },
      { title: 'Azure OpenAI (GPT-4o)', value: 'AzureOpenAI' },
    ]);
    expect(page.find('[data-test="no-provider"]').exists()).toBe(false);
  });

  it('counts the AI calls made on the page and restarts the count when the provider changes', async () => {
    const page = await mountPage(serve().client);
    expect(page.get('[data-test="calls"]').text()).toBe('0 calls');

    await advise(page);
    await advise(page);
    expect(page.get('[data-test="calls"]').text()).toBe('2 calls');

    await page.getComponent('[data-test="provider"]').setValue('AzureOpenAI');
    expect(page.get('[data-test="calls"]').text()).toBe('0 calls');
  });

  it('leaves a failed request out of the calls count but still refreshes the usage line', async () => {
    const { GET, client } = serve(() => answer(502, { title: 'The AI provider failed' }));
    const page = await mountPage(client);
    const before = usageCalls(GET);

    await advise(page);

    expect(page.get('[data-test="calls"]').text()).toBe('0 calls');
    expect(usageCalls(GET)).toBe(before + 1);
  });

  describe('book advisor', () => {
    it('shows the hint under the whole row, not inside the field', async () => {
      const page = await mountPage(serve().client);

      expect(page.get('[data-test="advisor-hint"]').text()).toContain('assess how well it fits your reading taste');
      expect(page.get('[data-test="query"]').text()).not.toContain('reading taste');
    });

    it('keeps Advise disabled while the query is blank', async () => {
      const page = await mountPage(serve().client);
      expect(page.get('[data-test="advise"]').attributes('disabled')).toBeDefined();

      await page.get('[data-test="query"] input').setValue('   ');
      expect(page.get('[data-test="advise"]').attributes('disabled')).toBeDefined();

      await page.get('[data-test="query"] input').setValue('Dune');
      expect(page.get('[data-test="advise"]').attributes('disabled')).toBeUndefined();
    });

    it('shows the assessment, sends the trimmed query with the provider, and reloads the usage', async () => {
      const { client, GET, POST } = serve();
      const page = await mountPage(client);
      expect(usageCalls(GET)).toBe(1);

      await advise(page, '  Dune  ');

      expect(POST).toHaveBeenCalledWith('/api/ai/advice', { params: { query: { provider: 'Anthropic' } }, body: { query: 'Dune' } });
      expect(page.get('[data-test="verdict"]').text()).toBe('Strong fit');
      expect(page.get('[data-test="score"]').text()).toBe('8 / 10');
      expect(page.get('[data-test="analysis"]').text()).toBe('You like epics.');
      expect(page.get('[data-test="pros"]').text()).toContain('Epic scope');
      expect(page.get('[data-test="cons"]').text()).toContain('Long');
      expect(page.get('[data-test="similar"]').text()).toContain('Foundation');
      expect(usageCalls(GET)).toBe(2);
    });

    it('advises on Enter', async () => {
      const { client, POST } = serve();
      const page = await mountPage(client);

      await page.get('[data-test="query"] input').setValue('Dune');
      await page.get('[data-test="query"] input').trigger('keyup', { key: 'Enter' });
      await flushPromises();

      expect(POST).toHaveBeenCalledTimes(1);
    });

    it('does not advise on Enter while blank', async () => {
      const { client, POST } = serve();
      const page = await mountPage(client);

      await page.get('[data-test="query"] input').trigger('keyup', { key: 'Enter' });

      expect(POST).not.toHaveBeenCalled();
    });

    it.each([[9, 'success'], [5, 'warning'], [2, 'error']])('colours a score of %i as %s', async (score, color) => {
      const page = await mountPage(serve(() => answer(200, { ...advice, suitabilityScore: score })).client);

      await advise(page);

      expect(page.get('[data-test="score"]').classes()).toContain(`bg-${color}`);
    });

    it('shows a failure and still reloads the usage', async () => {
      const { client, GET } = serve(() => answer(502, { detail: 'Upstream down.' }));
      const page = await mountPage(client);

      await advise(page);

      expect(page.get('[data-test="advisor-error"]').text()).toBe('AI request failed: Upstream down.');
      expect(page.find('[data-test="advisor-result"]').exists()).toBe(false);
      expect(usageCalls(GET)).toBe(2);
    });

    it('clears the result and the query', async () => {
      const page = await mountPage(serve().client);
      await advise(page);

      await page.get('[data-test="clear"]').trigger('click');

      expect(page.find('[data-test="advisor-result"]').exists()).toBe(false);
      expect((page.get('[data-test="query"] input').element as HTMLInputElement).value).toBe('');
    });
  });

  describe('shopping suggestions', () => {
    const shopping = (path: string) => (path === '/api/ai/shopping-suggestions' ? answer(200, suggestions) : answer(200, { added: true }));

    async function suggest(page: Page) {
      await page.get('[data-test="suggest"]').trigger('click');
      await flushPromises();
    }

    it('lists each recommendation and sends the provider', async () => {
      const { client, POST, GET } = serve(shopping);
      const page = await mountPage(client);

      await suggest(page);

      expect(POST).toHaveBeenCalledWith('/api/ai/shopping-suggestions', { params: { query: { provider: 'Anthropic' } } });
      expect(page.get('[data-test="summary"]').text()).toBe('You read a lot of space opera.');
      const rows = page.findAll('[data-test="recommendation"]');
      expect(rows).toHaveLength(2);
      expect(rows[0]!.text()).toContain('Hyperion');
      expect(rows[0]!.text()).toContain('Dan Simmons');
      expect(rows[0]!.text()).toContain('Like Dune.');
      expect(rows[0]!.get('[data-test="series-context"]').text()).toBe('Book 1 of 4');
      expect(rows[1]!.find('[data-test="series-context"]').exists()).toBe(false);
      expect(page.find('[data-test="suggest"]').exists()).toBe(false);
      expect(usageCalls(GET)).toBe(2);
    });

    it('says so when there are no suggestions', async () => {
      const page = await mountPage(serve(() => answer(200, { summary: '', recommendations: [] })).client);

      await suggest(page);

      expect(page.get('[data-test="none"]').text()).toBe('No suggestions at this time.');
    });

    it('shows a failure', async () => {
      const page = await mountPage(serve(() => answer(503, { detail: 'No AI provider is set up.' })).client);

      await suggest(page);

      expect(page.get('[data-test="shopping-error"]').text()).toBe('AI request failed: No AI provider is set up.');
    });

    it('dismisses and refreshes', async () => {
      const { client, POST } = serve(shopping);
      const page = await mountPage(client);
      await suggest(page);

      await page.get('[data-test="refresh"]').trigger('click');
      await flushPromises();
      expect(POST).toHaveBeenCalledTimes(2);

      await page.get('[data-test="dismiss"]').trigger('click');
      expect(page.find('[data-test="recommendation"]').exists()).toBe(false);
      expect(page.find('[data-test="suggest"]').exists()).toBe(true);
    });

    it.each([
      ['a validation problem', () => answer(400, { title: 'One or more validation errors occurred.', errors: { title: ['A title is required.'] } }), 'A title is required.'],
      ['a thrown error', () => Promise.reject(new Error('offline')), 'offline'],
    ])('shows %s on that recommendation when adding to the wishlist fails', async (_name, fail, reason) => {
      const { client } = serve((path) => (path === '/api/ai/shopping-suggestions' ? answer(200, suggestions) : fail()));
      const page = await mountPage(client);
      await suggest(page);

      await page.findAll('[data-test="add"]')[0]!.trigger('click');
      await flushPromises();

      const rows = page.findAll('[data-test="recommendation"]');
      expect(rows[0]!.get('[data-test="add-error"]').text()).toBe(`Could not add to the wishlist: ${reason}`);
      expect(rows[1]!.find('[data-test="add-error"]').exists()).toBe(false);
    });

    it('adds a recommendation to the wishlist and leaves the list as it was, added or not', async () => {
      let added = true;
      const { client, POST } = serve((path) => (path === '/api/ai/shopping-suggestions' ? answer(200, suggestions) : answer(200, { added })));
      const page = await mountPage(client);
      await suggest(page);

      await page.findAll('[data-test="add"]')[0]!.trigger('click');
      added = false;
      await page.findAll('[data-test="add"]')[0]!.trigger('click');
      await flushPromises();

      expect(POST).toHaveBeenLastCalledWith('/api/ai/shopping-suggestions/wishlist', { body: { title: 'Hyperion', author: 'Dan Simmons' } });
      expect(POST).toHaveBeenCalledTimes(3);
      expect(page.findAll('[data-test="recommendation"]')).toHaveLength(2);
      expect(page.find('[data-test="shopping-error"]').exists()).toBe(false);
    });
  });

  it('reloads the usage after suggesting genres and groupings', async () => {
    const { client, GET } = serve((path) => (path.includes('collection') ? answer(200, { summary: '', groupings: [] }) : answer(200, { suggestedGenres: [], reasoning: '' })));
    const usage = GET.getMockImplementation()!;
    GET.mockImplementation((path: string) => (path === '/api/ai/genre-cleanup'
      ? Promise.resolve(answer(200, { books: [{ id: 1, title: 'Dune', subtitle: null, author: 'F', currentGenres: [] }] }))
      : usage(path)));
    const page = await mountPage(client);
    const before = usageCalls(GET);

    await page.get('[data-test="load-books"]').trigger('click');
    await flushPromises();
    await page.get('[data-test="suggest-genres"]').trigger('click');
    await flushPromises();
    expect(usageCalls(GET)).toBe(before + 1);

    await page.get('[data-test="suggest-collections"]').trigger('click');
    await flushPromises();
    expect(usageCalls(GET)).toBe(before + 2);
  });

  it('passes the provider picked in the picker', async () => {
    const { client, POST } = serve();
    const page = await mountPage(client);

    await page.getComponent('[data-test="provider"]').setValue('AzureOpenAI');
    await advise(page);

    expect((POST.mock.calls[0] as unknown as [string, { params: { query: unknown } }])[1].params.query).toEqual({ provider: 'AzureOpenAI' });
  });
});
