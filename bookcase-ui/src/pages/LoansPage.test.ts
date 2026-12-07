import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter } from 'vue-router';
import LendDialog from './LendDialog.vue';
import LoansPage from './LoansPage.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function openLoan(loanId: number, borrowerName: string, extra: Record<string, unknown> = {}) {
  return {
    loanId, copyId: loanId, bookId: loanId + 100, title: `Book ${loanId}`, author: null, coverUrl: null,
    borrowerName, lentOn: '2026-03-01', dueOn: null, copyLabel: null, isOverdue: false, ...extra,
  };
}

const annFirst = openLoan(1, 'Ann', {
  author: 'Isaac Asimov', coverUrl: 'https://covers.example/1.jpg', dueOn: '2026-03-15', copyLabel: 'signed', isOverdue: true,
});
const annSecond = openLoan(2, 'Ann');
const bob = openLoan(3, 'Bob & Co');
const returned = { loanId: 9, bookId: 109, title: 'Dune', borrowerName: 'Cy', lentOn: '2026-01-02', returnedOn: '2026-02-03' };

function answer(status: number, body?: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

// A stand-in server: tests change `loans` and `history` between calls.
function serve(loans: unknown[], post = vi.fn().mockResolvedValue(answer(204))) {
  const server = {
    loans,
    history: [returned] as unknown[],
    post,
    get: vi.fn(),
    client: undefined as unknown as ApiClient,
  };
  server.get.mockImplementation((path: string) =>
    Promise.resolve(answer(200, path === '/api/loans' ? server.loans : server.history)));
  server.client = { GET: server.get, POST: post } as unknown as ApiClient;
  return server;
}

async function mountPage(client: ApiClient) {
  const router = createRouter({
    history: createMemoryHistory('/app/'),
    routes: [
      { path: '/loans', name: 'loans', component: LoansPage },
      { path: '/books/:id(\\d+)', name: 'book-detail', component: { render: () => null } },
    ],
  });
  await router.push('/loans');
  const inlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };
  const page = mount(LoansPage, {
    props: { client },
    global: { plugins: [router, createBookcaseVuetify()], stubs: { VDialog: inlineDialog } },
  });
  await flushPromises();
  return page;
}

type Page = Awaited<ReturnType<typeof mountPage>>;

async function openHistory(page: Page) {
  await page.get('.v-expansion-panel-title').trigger('click');
  await flushPromises();
}

const historyCalls = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/loans/history').length;

describe('LoansPage', () => {
  it('shows a spinner until the loans arrive', () => {
    const router = createRouter({ history: createMemoryHistory('/app/'), routes: [{ path: '/', component: { render: () => null } }] });
    const client = { GET: vi.fn(() => new Promise(() => undefined)) } as unknown as ApiClient;
    const page = mount(LoansPage, { props: { client }, global: { plugins: [router, createBookcaseVuetify()] } });

    expect(page.find('[data-test="loading"]').exists()).toBe(true);
    expect(page.find('[data-test="empty"]').exists()).toBe(false);
  });

  it('groups loans by borrower in the server order, with a count each', async () => {
    const page = await mountPage(serve([annFirst, annSecond, bob]).client);

    expect(page.findAll('[data-test="borrower"]').map((b) => b.text())).toEqual(['Ann', 'Bob & Co']);
    expect(page.findAll('[data-test="count"]').map((c) => c.text())).toEqual(['2 books', '1 book']);
    const groups = page.findAll('[data-test="group"]');
    expect(groups[0]?.findAll('[data-test="title"]').map((t) => t.text())).toEqual(['Book 1', 'Book 2']);
  });

  it('describes each loan', async () => {
    const page = await mountPage(serve([annFirst, annSecond]).client);
    const [first, second] = page.findAll('[data-test="loan"]');

    expect(first?.get('[data-test="title"]').attributes('href')).toBe('/app/books/101');
    expect(first?.get('[data-test="cover-link"]').attributes('href')).toBe('/app/books/101');
    expect(first?.find('[data-test="cover"]').exists()).toBe(true);
    expect(first?.get('[data-test="copy-label"]').text()).toBe('signed');
    expect(first?.get('[data-test="author"]').text()).toBe('Isaac Asimov');
    expect(first?.get('[data-test="since"]').text()).toBe('since 1 Mar 2026');
    expect(first?.get('[data-test="due"]').text()).toBe('due 15 Mar 2026');
    expect(second?.find('[data-test="cover"]').exists()).toBe(false);
    expect(second?.get('[data-test="no-cover"]').attributes('aria-label')).toBe('No cover');
    expect(second?.find('[data-test="copy-label"]').exists()).toBe(false);
    expect(second?.find('[data-test="author"]').exists()).toBe(false);
    expect(second?.get('[data-test="due"]').text()).toBe('no return date');
  });

  it('marks a loan overdue only when the server says so', async () => {
    const page = await mountPage(serve([annFirst, openLoan(2, 'Ann', { dueOn: '2020-01-01' })]).client);
    const [first, second] = page.findAll('[data-test="loan"]');

    expect(first?.find('[data-test="overdue"]').text()).toBe('Overdue');
    expect(second?.find('[data-test="overdue"]').exists()).toBe(false);
  });

  it('links to the calendar only where there is a due date', async () => {
    const page = await mountPage(serve([annFirst, annSecond, bob]).client);
    const loans = page.findAll('[data-test="loan"]');

    expect(loans[0]?.get('[data-test="calendar"]').attributes('href')).toBe('/api/loans/1/calendar.ics');
    expect(loans[1]?.find('[data-test="calendar"]').exists()).toBe(false);
    const all = page.findAll('[data-test="calendar-all"]');
    expect(all).toHaveLength(1);
    expect(all[0]?.attributes('href')).toBe('/api/loans/calendar.ics?borrower=Ann');
  });

  it('encodes the borrower in the add-all link', async () => {
    const page = await mountPage(serve([openLoan(3, 'Bob & Co', { dueOn: '2026-04-01' })]).client);

    expect(page.get('[data-test="calendar-all"]').attributes('href')).toBe('/api/loans/calendar.ics?borrower=Bob%20%26%20Co');
  });

  it('removes a returned row in place, and an emptied group with it', async () => {
    const server = serve([annFirst, annSecond, bob]);
    const page = await mountPage(server.client);

    await page.findAll('[data-test="return"]')[2]?.trigger('click');
    await flushPromises();

    expect(server.post).toHaveBeenCalledWith('/api/loans/{loanId}/return', { params: { path: { loanId: 3 } } });
    expect(page.findAll('[data-test="borrower"]').map((b) => b.text())).toEqual(['Ann']);
    await page.findAll('[data-test="return"]')[0]?.trigger('click');
    await flushPromises();
    expect(page.findAll('[data-test="title"]').map((t) => t.text())).toEqual(['Book 2']);
    expect(page.find('[data-test="count"]').text()).toBe('1 book');
    expect(server.get.mock.calls.filter(([path]) => path === '/api/loans')).toHaveLength(1);
  });

  it('disables a loan\'s button while its return is in flight', async () => {
    let finish: (value: unknown) => void = () => undefined;
    const post = vi.fn(() => new Promise((resolve) => { finish = resolve; }));
    const page = await mountPage(serve([annFirst, annSecond], post).client);

    await page.findAll('[data-test="return"]')[0]?.trigger('click');
    await page.findAll('[data-test="return"]')[0]?.trigger('click');

    expect(post).toHaveBeenCalledTimes(1);
    expect(page.findAll('[data-test="return"]')[0]?.attributes('disabled')).toBeDefined();
    expect(page.findAll('[data-test="return"]')[1]?.attributes('disabled')).toBeUndefined();
    finish(answer(204));
    await flushPromises();
    expect(page.findAll('[data-test="loan"]')).toHaveLength(1);
  });

  it('shows a refused return under the header and reloads the list', async () => {
    const server = serve([annFirst, annSecond], vi.fn().mockResolvedValue(answer(409, { detail: 'That copy has already been returned.' })));
    const page = await mountPage(server.client);
    server.loans = [annSecond];

    await page.findAll('[data-test="return"]')[0]?.trigger('click');
    await flushPromises();

    expect(page.get('[data-test="error"]').text()).toBe('That copy has already been returned.');
    expect(page.findAll('[data-test="title"]').map((t) => t.text())).toEqual(['Book 2']);
  });

  it('words a refusal without a reason from its status, and a missing loan as gone', async () => {
    const server = serve([annFirst], vi.fn().mockResolvedValue(answer(500)));
    const page = await mountPage(server.client);
    await page.get('[data-test="return"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('Could not return the loan. The server answered 500.');

    server.post.mockResolvedValue(answer(404));
    await page.get('[data-test="return"]').trigger('click');
    await flushPromises();
    expect(page.get('[data-test="error"]').text()).toBe('That loan no longer exists; the list has been reloaded.');
  });

  it('reloads the history after a return when it has been loaded', async () => {
    const server = serve([annFirst, annSecond]);
    const page = await mountPage(server.client);
    await openHistory(page);
    expect(historyCalls(server.get)).toBe(1);

    await page.findAll('[data-test="return"]')[0]?.trigger('click');
    await flushPromises();

    expect(historyCalls(server.get)).toBe(2);
  });

  it('shows the empty state with the lending hint', async () => {
    const page = await mountPage(serve([]).client);

    expect(page.get('[data-test="empty"]').text()).toContain('Nothing is out on loan.');
    expect(page.get('[data-test="empty"]').text()).toContain('You can also press Lend on a book\'s own page.');
  });

  it('says so when the loans cannot be loaded', async () => {
    const client = { GET: vi.fn().mockResolvedValue(answer(500)) } as unknown as ApiClient;
    const page = await mountPage(client);

    expect(page.get('[data-test="failed"]').text()).toBe('The server answered 500.');
  });

  it('loads the history on the first expand only', async () => {
    const server = serve([annFirst]);
    const page = await mountPage(server.client);
    expect(historyCalls(server.get)).toBe(0);

    await openHistory(page);
    await openHistory(page);
    await openHistory(page);

    expect(historyCalls(server.get)).toBe(1);
    const rows = page.findAll('[data-test="history-row"]');
    expect(rows).toHaveLength(1);
    expect(rows[0]?.get('[data-test="history-title"]').attributes('href')).toBe('/app/books/109');
    expect(rows[0]?.text()).toContain('Cy');
    expect(rows[0]?.text()).toContain('lent 2 Jan 2026 · returned 3 Feb 2026');
  });

  it('says when nothing has been returned yet', async () => {
    const server = serve([annFirst]);
    server.history.length = 0;
    const page = await mountPage(server.client);

    await openHistory(page);

    expect(page.get('[data-test="history-empty"]').text()).toBe('No returned loans yet.');
  });

  describe('lending a book', () => {
    const dialog = (page: Page) => page.getComponent(LendDialog);

    it('opens the search dialog from the Lend a book button', async () => {
      const page = await mountPage(serve([annFirst]).client);
      expect(dialog(page).props('modelValue')).toBe(false);

      await page.get('[data-test="lend-book"]').trigger('click');

      expect(page.get('[data-test="lend-book"]').text()).toBe('Lend a book');
      expect(dialog(page).props()).toMatchObject({ modelValue: true, copies: [], initialCopyId: null, searchable: true });
    });

    it('shows the message and reloads the open loans after a lend', async () => {
      const server = serve([annFirst]);
      const page = await mountPage(server.client);
      server.loans = [annFirst, bob];

      dialog(page).vm.$emit('lent', 'Lent to Bob & Co');
      await flushPromises();

      expect(page.get('[data-test="notice"]').text()).toBe('Lent to Bob & Co');
      expect(page.findAll('[data-test="borrower"]').map((b) => b.text())).toEqual(['Ann', 'Bob & Co']);
      expect(historyCalls(server.get)).toBe(0);
    });

    it('reloads the history too once it has been loaded', async () => {
      const server = serve([annFirst]);
      const page = await mountPage(server.client);
      await openHistory(page);

      dialog(page).vm.$emit('lent', 'Lent to Bob & Co');
      await flushPromises();

      expect(historyCalls(server.get)).toBe(2);
    });
  });
});
