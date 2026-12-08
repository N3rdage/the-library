import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, RouterLinkStub } from '@vue/test-utils';
import HomeDashboard from './HomeDashboard.vue';
import type { ApiClient } from '../api/client';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

const dashboard = {
  totalBooks: 42,
  totalAuthors: 7,
  topAuthors: [
    { canonicalAuthorId: 3, author: 'Stephen King', count: 12 },
    { canonicalAuthorId: 5, author: 'Iain Banks', count: 6 },
  ],
  topGenres: [
    { genre: 'Horror', count: 9 },
    { genre: 'Science fiction', count: 3 },
  ],
};

function ok(data: unknown) {
  return { data, response: new Response(null, { status: 200 }) };
}

// The dashboard and the open loans are separate requests, answered by path.
function clientAnswering(result: unknown, loans: unknown = ok([])) {
  return { GET: vi.fn((path: string) => Promise.resolve(path === '/api/loans' ? loans : result)) } as unknown as ApiClient;
}

function loan(id: number, title: string, dueOn: string | null, isOverdue = false) {
  return { loanId: id, copyId: id, bookId: id + 100, title, author: null, coverUrl: null, borrowerName: 'Sam', lentOn: '2026-01-01', dueOn, copyLabel: null, isOverdue };
}

async function mountWith(client: ApiClient) {
  const page = mount(HomeDashboard, {
    props: { client },
    global: { plugins: [createBookcaseVuetify()], stubs: { RouterLink: RouterLinkStub } },
  });
  await flushPromises();
  return page;
}

function barValues(rows: { get: (selector: string) => { attributes: (name: string) => string | undefined } }[]) {
  return rows.map((r) => Number(r.get('[role="progressbar"]').attributes('aria-valuenow')));
}

describe('HomeDashboard', () => {
  it('shows the two totals', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('[data-test="total-books"]').text()).toBe('Books in collection42');
    expect(page.get('[data-test="total-authors"]').text()).toBe('Unique authors7');
  });

  it('lists the top authors with a link to each author page and bars scaled to the longest', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('#top-authors-heading').text()).toBe('Top 10 authors');
    const rows = page.findAll('[data-test="top-author"]');
    expect(rows.map((r) => r.text())).toEqual(['Stephen King12', 'Iain Banks6']);
    const authorLinks = page.findAllComponents(RouterLinkStub)
      .map((l) => l.props('to'))
      .filter((to) => typeof to === 'object' && to.name === 'author-detail');
    expect(authorLinks).toEqual([
      { name: 'author-detail', params: { id: '3' } },
      { name: 'author-detail', params: { id: '5' } },
    ]);
    expect(barValues(rows)).toEqual([100, 50]);
  });

  it('lists the top genres with bars scaled to the longest', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.get('#top-genres-heading').text()).toBe('Top 10 genres');
    const rows = page.findAll('[data-test="top-genre"]');
    expect(rows.map((r) => r.text())).toEqual(['Horror9', 'Science fiction3']);
    const [first, second] = barValues(rows);
    expect(first).toBe(100);
    expect(second).toBeCloseTo(33.33, 1);
  });

  it('says so when there are no books or genres yet', async () => {
    const page = await mountWith(clientAnswering(ok({ totalBooks: 0, totalAuthors: 0, topAuthors: [], topGenres: [] })));

    expect(page.get('[data-test="authors-empty"]').text()).toBe('No books yet. Add one to see your top authors.');
    expect(page.get('[data-test="genres-empty"]').text()).toBe('No genres recorded yet.');
  });

  it('lists the loans due back soonest first, at most five, linking to each book', async () => {
    const loans = [
      loan(1, 'F', '2026-07-01'), loan(2, 'B', '2026-02-03', true), loan(3, 'D', '2026-05-01'),
      loan(4, 'A', '2026-01-03', true), loan(5, 'C', '2026-04-01'), loan(6, 'E', '2026-06-01'),
    ];
    const page = await mountWith(clientAnswering(ok(dashboard), ok(loans)));

    expect(page.get('#due-back-heading').text()).toBe('Due back');
    const rows = page.findAll('[data-test="due-loan"]');
    expect(rows.map((r) => r.text())).toEqual([
      'A · Sam · due 3 Jan 2026', 'B · Sam · due 3 Feb 2026', 'C · Sam · due 1 Apr 2026',
      'D · Sam · due 1 May 2026', 'E · Sam · due 1 Jun 2026',
    ]);
    const bookLinks = page.findAllComponents(RouterLinkStub)
      .map((l) => l.props('to'))
      .filter((to) => typeof to === 'object' && to.name === 'book-detail');
    expect(bookLinks[0]).toEqual({ name: 'book-detail', params: { id: '104' } });
    expect(page.findAll('[data-test="due-overdue"]')).toHaveLength(2);
    expect(page.find('[data-test="due-open-ended"]').exists()).toBe(false);
    const toLoans = page.findAllComponents(RouterLinkStub).filter((l) => l.attributes('data-test') === 'due-back-all');
    expect(toLoans.map((l) => l.props('to'))).toEqual([{ name: 'loans' }]);
  });

  it('counts the open loans that have no return date', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard), ok([loan(1, 'A', '2026-01-03'), loan(2, 'B', null), loan(3, 'C', null)])));

    expect(page.findAll('[data-test="due-loan"]')).toHaveLength(1);
    expect(page.get('[data-test="due-open-ended"]').text()).toBe('2 more out, no return date');
  });

  it('drops "more" when no open loan has a return date', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard), ok([loan(1, 'A', null), loan(2, 'B', null)])));

    expect(page.findAll('[data-test="due-loan"]')).toHaveLength(0);
    expect(page.get('[data-test="due-open-ended"]').text()).toBe('2 out, no return date');
  });

  it('hides the Due back card when nothing is out', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard)));

    expect(page.find('[data-test="due-back"]').exists()).toBe(false);
  });

  it('keeps the dashboard and hides the card when the loans request fails', async () => {
    const page = await mountWith(clientAnswering(ok(dashboard), { error: {}, response: new Response(null, { status: 500 }) }));

    expect(page.find('[data-test="due-back"]').exists()).toBe(false);
    expect(page.get('[data-test="total-books"]').text()).toBe('Books in collection42');

    const client = { GET: vi.fn((path: string) => (path === '/api/loans' ? Promise.reject(new Error('offline')) : Promise.resolve(ok(dashboard)))) } as unknown as ApiClient;
    const thrown = await mountWith(client);
    expect(thrown.find('[data-test="due-back"]').exists()).toBe(false);
    expect(thrown.get('[data-test="total-authors"]').text()).toBe('Unique authors7');
  });

  it('shows the status when the server refuses', async () => {
    const page = await mountWith(clientAnswering({ error: {}, response: new Response(null, { status: 500 }) }));

    expect(page.get('[data-test="dashboard-failed"]').text()).toContain('The server answered 500.');
  });

  it('shows a connection message when the request fails', async () => {
    const client = { GET: vi.fn().mockRejectedValue(new Error('offline')) } as unknown as ApiClient;

    const page = await mountWith(client);

    expect(page.get('[data-test="dashboard-failed"]').text()).toContain('Could not reach the server');
  });
});
