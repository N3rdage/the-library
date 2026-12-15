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

const run = (id: number, extra: Record<string, unknown> = {}) => ({
  id,
  kind: 'Cover',
  startedAt: '2026-03-01T00:00:00Z',
  finishedAt: null,
  dollarLimit: 2,
  bookLimit: 40,
  booksExamined: 12,
  spentUsd: 0.0042,
  state: 'Finished',
  stopReason: null,
  inputTokens: 1234,
  outputTokens: 567,
  unpricedModels: [],
  ...extra,
});

const runsResponse = (runs: unknown[] = [], availableKinds: string[] = ['BookGenres', 'Cover']) => ({
  availableKinds,
  pilotBookLimit: 10,
  firstDollarLimit: 0.5,
  maxDollarLimit: 10000,
  runs,
});

// `get` sees the proposal loads only; the runs have their own mock.
function serve(
  rows: unknown[] = [proposal(1), proposal(2)],
  post = vi.fn(),
  runs = vi.fn().mockResolvedValue(answer(200, runsResponse())),
  bookRows: unknown[] = [],
) {
  const get = vi.fn().mockResolvedValue(answer(200, rows));
  const books = vi.fn().mockResolvedValue(answer(200, bookRows));
  const GET = (path: string, options: unknown) => {
    if (path === '/api/tidy/runs') return runs();
    if (path === '/api/tidy/proposals/books') return books(path, options);
    return get(path, options);
  };
  const client = { GET, POST: post } as unknown as ApiClient;
  return { get, post, runs, books, client };
}

const bookSummary = (bookId: number, proposalIds: number[]) => ({
  bookId,
  title: `Invented Book ${bookId}`,
  coverUrl: null,
  authors: ['Ada Fenwick'],
  works: [{ title: `Work of ${bookId}`, authors: ['Ada Fenwick'] }],
  proposalIds,
});

async function mountPage(client: ApiClient, width = 1200) {
  window.innerWidth = width;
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

describe('TidyPage runs', () => {
  afterEach(() => vi.useRealTimers());

  const withRuns = (runs: unknown[], kinds?: string[], post = vi.fn()) =>
    serve([proposal(1)], post, vi.fn().mockResolvedValue(answer(200, runsResponse(runs, kinds))));

  it('says so when no kind is available', async () => {
    const page = await mountPage(withRuns([], []).client);

    expect(page.get('[data-test="no-kinds"]').text()).toBe('No tidy-up kinds are available yet.');
    expect(page.find('[data-test="start-run"]').exists()).toBe(false);
  });

  it('offers the pilot limits for a kind that never ran, and the last run limits otherwise', async () => {
    const page = await mountPage(withRuns([run(1, { kind: 'Cover' })]).client);

    expect(page.get('[data-test="start-kind"] .v-select__selection').text()).toBe('Book genres');
    expect((page.get('[data-test="dollar-limit"] input').element as HTMLInputElement).value).toBe('0.5');
    expect((page.get('[data-test="book-limit"] input').element as HTMLInputElement).value).toBe('10');

    (page.getComponent('[data-test="start-kind"]') as VueWrapper).vm.$emit('update:modelValue', 'Cover');
    await flushPromises();

    expect((page.get('[data-test="dollar-limit"] input').element as HTMLInputElement).value).toBe('2');
    expect((page.get('[data-test="book-limit"] input').element as HTMLInputElement).value).toBe('40');
    expect(page.get('[data-test="tidy-start"]').text()).toContain('The run stops at whichever limit comes first.');
  });

  it('draws the history with progress, spend and the stop reason', async () => {
    const page = await mountPage(withRuns([run(1, { stopReason: 'Dollar limit reached.' }), run(2, { spentUsd: 1.5, state: 'Stopped' })]).client);

    const rows = page.findAll('[data-test="tidy-run"]');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.get('[data-test="run-state"]').text()).toBe('Finished');
    expect(rows[0]!.get('[data-test="run-books"]').text()).toBe('12 of 40 books');
    expect(rows[0]!.get('[data-test="run-spend"]').text()).toBe('$0.0042 of $2.00');
    expect(rows[0]!.get('[data-test="run-reason"]').text()).toBe('Dollar limit reached.');
    expect(rows[1]!.get('[data-test="run-spend"]').text()).toBe('$1.50 of $2.00');
    expect(rows[1]!.find('[data-test="run-reason"]').exists()).toBe(false);
    expect(page.find('[data-test="stop-run"]').exists()).toBe(false);
  });

  it('starts a run with the chosen limits and reloads the runs', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { id: 5 }));
    const { runs, client } = withRuns([], undefined, post);
    const page = await mountPage(client);
    await page.get('[data-test="book-limit"] input').setValue('25');

    await page.get('[data-test="start-run"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/runs', { body: { kind: 'BookGenres', dollarLimit: 0.5, bookLimit: 25 } });
    expect(runs).toHaveBeenCalledTimes(2);
    expect(page.find('[data-test="run-error"]').exists()).toBe(false);
  });

  it('says the dollar limit is optional, and sends no limit when it is blank', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { id: 5 }));
    const page = await mountPage(withRuns([], undefined, post).client);
    expect(page.get('[data-test="tidy-start"]').text()).toContain('Optional. Leave blank to run to the book limit.');

    await page.get('[data-test="dollar-limit"] input').setValue('');
    await page.get('[data-test="start-run"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/runs', { body: { kind: 'BookGenres', dollarLimit: null, bookLimit: 10 } });
  });

  it('offers no dollar limit after a run of the kind that had none', async () => {
    const page = await mountPage(withRuns([run(1, { kind: 'BookGenres', dollarLimit: null })]).client);

    expect((page.get('[data-test="dollar-limit"] input').element as HTMLInputElement).value).toBe('');
  });

  it('shows the refusal when a dollar limit has no price', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { dollarLimit: ['No price for model-a.'] } }));
    const page = await mountPage(withRuns([], undefined, post).client);

    await page.get('[data-test="start-run"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="tidy-start"] [data-test="run-error"]').text()).toBe('No price for model-a.');
  });

  it('shows the tokens and cost on each run', async () => {
    const page = await mountPage(withRuns([run(1, { spentUsd: 0.42 })]).client);

    expect(page.get('[data-test="run-usage"]').text()).toBe('1,234 in / 567 out tokens, about $0.42');
  });

  it('shows a refused start in the panel', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'A run is already going.' }));
    const page = await mountPage(withRuns([], undefined, post).client);

    await page.get('[data-test="start-run"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="tidy-start"] [data-test="run-error"]').text()).toBe('A run is already going.');
  });

  it('disables start while a run is running or a start is in flight', async () => {
    const running = await mountPage(withRuns([run(1, { state: 'Running' })]).client);
    expect(running.get('[data-test="start-run"]').attributes('disabled')).toBeDefined();

    let finish: (value: unknown) => void = () => {};
    const post = vi.fn().mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    const idle = await mountPage(withRuns([], undefined, post).client);
    expect(idle.get('[data-test="start-run"]').attributes('disabled')).toBeUndefined();
    await idle.get('[data-test="start-run"]').trigger('click');
    expect(idle.get('[data-test="start-run"]').attributes('disabled')).toBeDefined();
    finish(answer(201, { id: 1 }));
    await flushPromises();
    expect(idle.get('[data-test="start-run"]').attributes('disabled')).toBeUndefined();
  });

  it('stops the running run and shows a refusal', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'It already finished.' }));
    const page = await mountPage(withRuns([run(7, { state: 'Running' })], undefined, post).client);

    await page.get('[data-test="stop-run"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/tidy/runs/{id}/stop', { params: { path: { id: 7 } } });
    expect(page.get('[data-test="run-error"]').text()).toBe('It already finished.');
  });

  it('refreshes every three seconds while running, reloads the proposals when it ends, then stops polling', async () => {
    vi.useFakeTimers();
    const runs = vi.fn()
      .mockResolvedValueOnce(answer(200, runsResponse([run(1, { state: 'Running' })])))
      .mockResolvedValueOnce(answer(200, runsResponse([run(1, { state: 'Running' })])))
      .mockResolvedValue(answer(200, runsResponse([run(1)])));
    const { get, client } = serve([proposal(1)], vi.fn(), runs);
    const page = await mountPage(client);
    expect(runs).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(3000);
    expect(runs).toHaveBeenCalledTimes(2);
    expect(get).toHaveBeenCalledTimes(1);

    await vi.advanceTimersByTimeAsync(3000);
    expect(runs).toHaveBeenCalledTimes(3);
    expect(get).toHaveBeenCalledTimes(2);
    expect(page.find('[data-test="stop-run"]').exists()).toBe(false);

    await vi.advanceTimersByTimeAsync(9000);
    expect(runs).toHaveBeenCalledTimes(3);
  });

  it('stops refreshing when the page unmounts', async () => {
    vi.useFakeTimers();
    const { runs, client } = withRuns([run(1, { state: 'Running' })]);
    const page = await mountPage(client);

    page.unmount();
    await vi.advanceTimersByTimeAsync(9000);

    expect(runs).toHaveBeenCalledTimes(1);
  });

  it('shows the book summary beside a suggestion about a book on a wide screen', async () => {
    const { books, client } = serve([proposal(1), proposal(2, { kind: 'GenreMerge' })], vi.fn(), undefined, [bookSummary(5, [1])]);
    const page = await mountPage(client, 1200);

    expect(books).toHaveBeenCalledWith('/api/tidy/proposals/books', query({ state: 'Waiting' }));
    const summaries = page.findAll('[data-test="tidy-book"]');
    expect(summaries).toHaveLength(1);
    expect(summaries[0]!.get('[data-test="book-title"]').text()).toBe('Invented Book 5');
    expect(summaries[0]!.get('[data-test="book-authors"]').text()).toBe('Ada Fenwick');
    expect(summaries[0]!.get('[data-test="book-work"]').text()).toContain('Work of 5');
    expect(page.findAll('[data-test="tidy-row"]')).toHaveLength(2);
    expect(page.findAll('[data-test="tidy-group"]')).toHaveLength(0);
  });

  it('groups suggestions under one title card per book on a phone, the rest after', async () => {
    const rows = [proposal(1), proposal(2, { kind: 'GenreMerge' }), proposal(3), proposal(4)];
    const { client } = serve(rows, vi.fn(), undefined, [bookSummary(5, [1, 3]), bookSummary(6, [4])]);
    const page = await mountPage(client, 400);

    const groups = page.findAll('[data-test="tidy-group"]');
    expect(groups).toHaveLength(3);
    expect(page.findAll('[data-test="tidy-book"]')).toHaveLength(2);
    expect(groups[0]!.findAll('[data-test="tidy-row"]')).toHaveLength(2);
    expect(groups[0]!.get('[data-test="book-title"]').text()).toBe('Invented Book 5');
    expect(groups[1]!.get('[data-test="book-title"]').text()).toBe('Invented Book 6');
    expect(groups[2]!.find('[data-test="tidy-book"]').exists()).toBe(false);
    expect(groups[2]!.get('h2').text()).toBe('Subject 2');
  });

  describe('per-book actions', () => {
    const rows = [proposal(1), proposal(2, { confidence: 30 }), proposal(3), proposal(4, { state: 'Accepted' })];
    const books = [bookSummary(5, [1, 2]), bookSummary(6, [4])];
    const results = (ids: number[], failing: number[] = []) =>
      ids.map((id) => (failing.includes(id) ? { id, succeeded: false, error: `Cannot ${id}.` } : { id, succeeded: true, error: null }));
    const ticks = (page: VueWrapper) => page.findAll('[data-test="book-confirm-tick"] input').map((box) => (box.element as HTMLInputElement).checked);

    it('shows the buttons once per book on a wide screen, only for a book with a waiting suggestion', async () => {
      const page = await mountPage(serve(rows, vi.fn(), undefined, books).client, 1200);

      expect(page.findAll('[data-test="book-accept-all"]')).toHaveLength(1);
      expect(page.findAll('[data-test="book-reject-all"]')).toHaveLength(1);
      const cards = page.findAll('[data-test="tidy-row"]');
      expect(cards).toHaveLength(4);
    });

    it('shows the buttons in each waiting book title card on a phone', async () => {
      const page = await mountPage(serve(rows, vi.fn(), undefined, books).client, 400);

      const groups = page.findAll('[data-test="tidy-group"]');
      expect(groups[0]!.find('[data-test="book-accept-all"]').exists()).toBe(true);
      expect(groups[1]!.find('[data-test="book-accept-all"]').exists()).toBe(false);
      expect(groups[2]!.find('[data-test="book-accept-all"]').exists()).toBe(false);
    });

    it('starts low confidence unticked, and accepts exactly the ticked ids', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, results([1])));
      const { get, client } = serve(rows, post, undefined, books);
      const page = await mountPage(client, 400);

      await page.get('[data-test="book-accept-all"]').trigger('click');
      expect(page.get('[data-test="book-confirm-dialog"]').text()).toContain('Accept suggestions for Invented Book 5?');
      expect(page.get('[data-test="book-confirm-note"]').text()).toContain('Suggestions under 50% confidence are left unticked');
      expect(page.findAll('[data-test="book-confirm-item"]')).toHaveLength(2);
      expect(page.findAll('[data-test="book-confirm-confidence"]').map((c) => c.text())).toEqual(['85%', '30%']);
      expect(ticks(page)).toEqual([true, false]);
      expect(page.get('[data-test="book-confirm-submit"]').text()).toBe('Accept 1');

      await page.get('[data-test="book-confirm-submit"]').trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/tidy/proposals/accept', { body: { ids: [1] } });
      expect(get).toHaveBeenCalledTimes(2);
      expect(page.get('[data-test="snackbar"]').text()).toBe('1 of 1 accepted.');
    });

    it('accepts a ticked low-confidence suggestion too, and cannot confirm at zero', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, results([1, 2])));
      const page = await mountPage(serve(rows, post, undefined, books).client, 400);
      await page.get('[data-test="book-accept-all"]').trigger('click');

      const boxes = page.findAll('[data-test="book-confirm-tick"] input');
      await boxes[1]!.setValue(true);
      expect(page.get('[data-test="book-confirm-submit"]').text()).toBe('Accept 2');
      await boxes[0]!.setValue(false);
      await boxes[1]!.setValue(false);
      expect(page.get('[data-test="book-confirm-submit"]').attributes('disabled')).toBeDefined();
      await boxes[0]!.setValue(true);
      await boxes[1]!.setValue(true);

      await page.get('[data-test="book-confirm-submit"]').trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/tidy/proposals/accept', { body: { ids: [1, 2] } });
    });

    it('rejects every suggestion of the book through the reject endpoint', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, results([1, 2])));
      const page = await mountPage(serve(rows, post, undefined, books).client, 400);

      await page.get('[data-test="book-reject-all"]').trigger('click');
      expect(page.get('[data-test="book-confirm-dialog"]').text()).toContain('Reject suggestions for Invented Book 5?');
      expect(page.find('[data-test="book-confirm-note"]').exists()).toBe(false);
      expect(ticks(page)).toEqual([true, true]);
      expect(page.get('[data-test="book-confirm-submit"]').text()).toBe('Reject 2');

      await page.get('[data-test="book-confirm-submit"]').trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/tidy/proposals/reject', { body: { ids: [1, 2] } });
      expect(page.get('[data-test="snackbar"]').text()).toBe('2 of 2 rejected.');
    });

    it('shows a failed result on its row', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, results([1, 2], [2])));
      const page = await mountPage(serve(rows, post, undefined, books).client, 400);

      await page.get('[data-test="book-reject-all"]').trigger('click');
      await page.get('[data-test="book-confirm-submit"]').trigger('click');
      await flushPromises();

      expect(page.get('[data-test="row-error"]').text()).toBe('Cannot 2.');
      expect(page.get('[data-test="snackbar"]').text()).toBe('1 of 2 rejected.');
      expect(page.get('[data-test="snackbar"]').attributes('color')).toBe('warning');
    });

    it('shows a page error when the call fails', async () => {
      const post = vi.fn().mockRejectedValue(new Error('offline'));
      const page = await mountPage(serve(rows, post, undefined, books).client, 400);

      await page.get('[data-test="book-reject-all"]').trigger('click');
      await page.get('[data-test="book-confirm-submit"]').trigger('click');
      await flushPromises();

      expect(page.get('[data-test="error"]').text()).toContain('Could not reject the suggestions.');
    });

    it('does nothing when the dialog is cancelled', async () => {
      const { post, client } = serve(rows, vi.fn(), undefined, books);
      const page = await mountPage(client, 400);

      await page.get('[data-test="book-reject-all"]').trigger('click');
      await page.get('[data-test="book-confirm-cancel"]').trigger('click');

      expect(post).not.toHaveBeenCalled();
    });

    it('disables the buttons while a decision is in flight', async () => {
      const post = vi.fn().mockReturnValue(new Promise(() => {}));
      const page = await mountPage(serve(rows, post, undefined, books).client, 400);

      await page.get('[data-test="accept"]').trigger('click');

      expect(page.get('[data-test="book-accept-all"]').attributes('disabled')).toBeDefined();
      expect(page.get('[data-test="book-reject-all"]').attributes('disabled')).toBeDefined();
    });
  });

  it('still lists the suggestions when the books call fails', async () => {
    const { books, client } = serve();
    books.mockRejectedValue(new Error('offline'));
    const page = await mountPage(client);

    expect(page.findAll('[data-test="tidy-row"]')).toHaveLength(2);
    expect(page.find('[data-test="tidy-book"]').exists()).toBe(false);
    expect(page.find('[data-test="error"]').exists()).toBe(false);
  });
});
