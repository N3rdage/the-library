import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import TidyPage from './TidyPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const proposal = (id: number, extra: Record<string, unknown> = {}) => ({
  id,
  runId: 1,
  kind: 'BookGenres',
  subjectKey: `k${id}`,
  subjectLabel: `Subject ${id}`,
  currentValue: `Old ${id}`,
  proposedValue: `New ${id}`,
  reason: `Because ${id}`,
  confidence: 85,
  state: 'Waiting',
  createdAt: '2026-03-01T00:00:00Z',
  decidedAt: null,
  ...extra,
});

// A dialog and a snackbar draw in place, so the test can read them.
const Inline = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function serve(rows: unknown[] = [proposal(1), proposal(2)], post = vi.fn()) {
  const get = vi.fn().mockResolvedValue(answer(200, rows));
  const client = { GET: get, POST: post } as unknown as ApiClient;
  return { get, post, client };
}

async function mountPage(client: ApiClient) {
  const page = mount(TidyPage, {
    props: { client },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: Inline, VSnackbar: Inline } },
  });
  await flushPromises();
  return page;
}

const query = (query: Record<string, string>) => ({ params: { query } });

describe('TidyPage', () => {
  it('loads waiting suggestions of every kind by default and draws each one', async () => {
    const { get, client } = serve();
    const page = await mountPage(client);

    expect(get).toHaveBeenCalledWith('/api/tidy/proposals', query({ state: 'Waiting' }));
    expect(page.get('h1').text()).toBe('Tidy-up');
    const rows = page.findAll('[data-test="tidy-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.get('h2').text()).toBe('Subject 1');
    expect(rows[0]!.get('[data-test="kind"]').text()).toBe('Book genres');
    expect(rows[0]!.get('[data-test="state"]').text()).toBe('Waiting');
    expect(rows[0]!.get('[data-test="confidence"]').text()).toBe('85%');
    expect(rows[0]!.get('[data-test="current"]').text()).toBe('Old 1');
    expect(rows[0]!.get('[data-test="proposed"]').text()).toBe('New 1');
    expect(rows[0]!.get('[data-test="reason"]').text()).toBe('Because 1');
  });

  it('says so when nothing matches and disables accept all', async () => {
    const page = await mountPage(serve([]).client);

    expect(page.get('[data-test="empty"]').text()).toBe('No suggestions match these filters.');
    expect(page.get('[data-test="accept-all"]').attributes('disabled')).toBeDefined();
  });

  it('reloads with the chosen filters and clears row errors', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { id: 1, succeeded: false, error: 'Gone.' }));
    const { get, client } = serve([proposal(1)], post);
    const page = await mountPage(client);
    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();
    expect(page.find('[data-test="row-error"]').exists()).toBe(true);

    (page.getComponent('[data-test="kind-filter"]') as VueWrapper).vm.$emit('update:modelValue', 'Cover');
    await flushPromises();

    expect(get).toHaveBeenLastCalledWith('/api/tidy/proposals', query({ kind: 'Cover', state: 'Waiting' }));
    expect(page.find('[data-test="row-error"]').exists()).toBe(false);
  });

  it('accepts a row and reloads', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { id: 1, succeeded: true, error: null }));
    const { get, client } = serve([proposal(1)], post);
    const page = await mountPage(client);

    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/proposals/{id}/accept', { params: { path: { id: 1 } } });
    expect(get).toHaveBeenCalledTimes(2);
  });

  it('rejects a row through the reject endpoint', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { id: 1, succeeded: true, error: null }));
    const page = await mountPage(serve([proposal(1)], post).client);

    await page.get('[data-test="reject"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/proposals/{id}/reject', { params: { path: { id: 1 } } });
  });

  it('keeps a row whose decision failed and shows why on it', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, { id: 1, succeeded: false, error: 'Already decided.' }));
    const { get, client } = serve([proposal(1), proposal(2)], post);
    const page = await mountPage(client);

    await page.get('[data-test="accept"]').trigger('click');
    await flushPromises();

    const rows = page.findAll('[data-test="tidy-row"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.get('[data-test="row-error"]').text()).toBe('Already decided.');
    expect(rows[1]!.find('[data-test="row-error"]').exists()).toBe(false);
    expect(get).toHaveBeenCalledTimes(1);
  });

  it('disables the buttons while a decision is in flight', async () => {
    let finish: (value: unknown) => void = () => {};
    const post = vi.fn().mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    const page = await mountPage(serve([proposal(1), proposal(2)], post).client);

    await page.get('[data-test="accept"]').trigger('click');

    const rows = page.findAll('[data-test="tidy-row"]');
    expect(rows[0]!.get('[data-test="accept"]').attributes('disabled')).toBeDefined();
    expect(rows[0]!.get('[data-test="reject"]').attributes('disabled')).toBeDefined();
    expect(rows[1]!.get('[data-test="accept"]').attributes('disabled')).toBeUndefined();
    expect(page.get('[data-test="accept-all"]').attributes('disabled')).toBeDefined();

    finish(answer(200, { id: 1, succeeded: true, error: null }));
    await flushPromises();
    expect(page.get('[data-test="accept-all"]').attributes('disabled')).toBeUndefined();
  });

  it('confirms accept all with the count, then reports how many were accepted', async () => {
    const post = vi.fn().mockResolvedValue(answer(200, [
      { id: 1, succeeded: true, error: null },
      { id: 2, succeeded: false, error: 'Cannot apply.' },
    ]));
    const { get, client } = serve([proposal(1), proposal(2), proposal(3, { state: 'Accepted' })], post);
    const page = await mountPage(client);

    await page.get('[data-test="accept-all"]').trigger('click');
    expect(page.get('[data-test="confirm-dialog"]').text()).toContain('Accept 2 suggestions?');
    expect(page.get('[data-test="confirm-body"]').text()).toBe(
      'The 2 waiting suggestions shown will be applied to your library. Any that cannot be applied stay waiting and show why.',
    );

    await page.get('[data-test="confirm-accept"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/proposals/accept', { body: { ids: [1, 2] } });
    expect(get).toHaveBeenCalledTimes(2);
    expect(page.get('[data-test="snackbar"]').text()).toBe('1 of 2 accepted.');
    expect(page.get('[data-test="snackbar"]').attributes('color')).toBe('warning');
    expect(page.get('[data-test="row-error"]').text()).toBe('Cannot apply.');
    expect(page.find('[data-test="confirm-dialog"]').exists()).toBe(false);
  });

  it('does not accept anything when the confirmation is cancelled', async () => {
    const { post, client } = serve([proposal(1)]);
    const page = await mountPage(client);

    await page.get('[data-test="accept-all"]').trigger('click');
    expect(page.get('[data-test="confirm-dialog"]').text()).toContain('Accept 1 suggestion?');
    await page.get('[data-test="confirm-cancel"]').trigger('click');

    expect(post).not.toHaveBeenCalled();
  });
});
