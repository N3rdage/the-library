import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import AssistantCollectionCard from './AssistantCollectionCard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const result = {
  summary: 'Two groups found.',
  groupings: [
    { suggestedName: 'Dune', type: 'Series', reasoning: 'Same saga.', bookTitles: ['Dune', 'Dune Messiah'] },
    { suggestedName: 'Short stories', type: 'Collection', reasoning: 'Anthologies.', bookTitles: ['Ubik'] },
  ],
};

function serve(post: (path: string) => unknown = (path) => (path.endsWith('/series') ? answer(200, { id: 7 }) : answer(200, result))) {
  const POST = vi.fn((path: string) => Promise.resolve(post(path)));
  return { POST, client: { POST } as unknown as ApiClient };
}

async function mountCard(client: ApiClient) {
  const card = mount(AssistantCollectionCard, {
    props: { client, provider: 'Anthropic' },
    global: { plugins: [createBookcaseVuetify()] },
  });
  await card.get('[data-test="suggest-collections"]').trigger('click');
  await flushPromises();
  return card;
}

describe('AssistantCollectionCard', () => {
  it('shows the spinner text while analysing', async () => {
    const { client } = serve(() => new Promise(() => undefined));
    const card = mount(AssistantCollectionCard, { props: { client, provider: null }, global: { plugins: [createBookcaseVuetify()] } });

    await card.get('[data-test="suggest-collections"]').trigger('click');

    expect(card.get('[data-test="suggesting-collections"]').text()).toBe('Analysing your library...');
  });

  it('lists the groupings, sends the provider and emits used', async () => {
    const { client, POST } = serve();
    const card = await mountCard(client);

    expect(POST).toHaveBeenCalledWith('/api/ai/collection-suggestions', { params: { query: { provider: 'Anthropic' } } });
    expect(card.get('[data-test="collection-summary"]').text()).toBe('Two groups found.');
    const groupings = card.findAll('[data-test="grouping"]');
    expect(groupings).toHaveLength(2);
    expect(groupings[0]!.text()).toContain('Dune');
    expect(groupings[0]!.get('[data-test="grouping-type"]').text()).toBe('Series');
    expect(groupings[0]!.text()).toContain('Same saga.');
    expect(groupings[0]!.findAll('[data-test="grouping-title"]').map((t) => t.text())).toEqual(['Dune', 'Dune Messiah']);
    expect(card.emitted('used')).toEqual([[true]]);
  });

  it('says so when there are no groupings', async () => {
    const card = await mountCard(serve(() => answer(200, { summary: '', groupings: [] })).client);

    expect(card.get('[data-test="no-groupings"]').text()).toBe("No groupings suggested — your uncategorised books don't form obvious collections.");
  });

  it('shows a failure and still emits used', async () => {
    const card = await mountCard(serve(() => answer(503, { detail: 'No AI provider is set up.' })).client);

    expect(card.get('[data-test="collection-error"]').text()).toBe('AI request failed: No AI provider is set up.');
    expect(card.emitted('used')).toEqual([[false]]);
  });

  it('creates the series from a grouping and leaves the suggestions', async () => {
    const { client, POST } = serve();
    const card = await mountCard(client);

    await card.findAll('[data-test="create"]')[1]!.trigger('click');
    await flushPromises();

    expect(POST).toHaveBeenLastCalledWith('/api/ai/collection-suggestions/series', {
      body: { name: 'Short stories', type: 'Collection', reasoning: 'Anthologies.', bookTitles: ['Ubik'] },
    });
    expect(card.find('[data-test="create-error"]').exists()).toBe(false);
    expect(card.findAll('[data-test="grouping"]')).toHaveLength(2);
  });

  it('shows the validation message above the groupings when creating fails', async () => {
    const refusal = { title: 'One or more validation errors occurred.', errors: { name: ['A series named “Dune” already exists.'] } };
    const card = await mountCard(serve((path) => (path.endsWith('/series') ? answer(400, refusal) : answer(200, result))).client);

    await card.findAll('[data-test="create"]')[0]!.trigger('click');
    await flushPromises();

    expect(card.get('[data-test="create-error"]').text()).toBe('A series named “Dune” already exists.');
    expect(card.findAll('[data-test="grouping"]')).toHaveLength(2);
  });

  it('dismisses and refreshes', async () => {
    const { client, POST } = serve();
    const card = await mountCard(client);

    await card.get('[data-test="refresh-collections"]').trigger('click');
    await flushPromises();
    expect(POST).toHaveBeenCalledTimes(2);
    expect(card.emitted('used')).toEqual([[true], [true]]);

    await card.get('[data-test="dismiss-collections"]').trigger('click');
    expect(card.find('[data-test="grouping"]').exists()).toBe(false);
    expect(card.find('[data-test="suggest-collections"]').exists()).toBe(true);
  });
});
