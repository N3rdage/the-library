import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const copy = (id: number, extra: object = {}) =>
  ({ id, condition: 'Good', label: null, notes: null, dateAcquired: null, disposition: 'Owned', openLoan: null, ...extra });
const loan = (loanId: number, borrowerName: string) => ({ loanId, borrowerName, lentOn: '2026-03-01', dueOn: null });
const removedCopy = copy(9, { disposition: 'Lost', removedOn: '2026-03-09', removalNote: null });

function bookWith(copies: object[]) {
  return {
    id: 9,
    title: 'Mort',
    category: 'Fiction',
    status: 'Read',
    rating: 4,
    notes: null,
    coverUrl: null,
    dateAdded: '2026-01-02T00:00:00Z',
    works: [{ id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '1987', genres: [], synopsis: null }],
    editions: [{
      id: 5, formatDisplay: 'Hardcover', isbn: '9780552131063', editionNumber: null, publisher: 'Corgi',
      datePrintedDisplay: 'Oct 1987', coverUrl: null, isUserSupplied: false, copies,
    }],
    tags: [],
    series: null,
    synopsis: null,
  };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

// Mounts the page, waits for the book, and opens every edition's folded copies.
async function mountPage(copies: object[], post = vi.fn().mockResolvedValue(answer(204, undefined))) {
  const get = vi.fn<(path: string, init?: unknown) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, bookWith(copies)) : answer(200, [])));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: vi.fn(), POST: post, DELETE: vi.fn() } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  for (const toggle of page.findAll('[data-test="copies-toggle"]')) await toggle.trigger('click');
  return { page, get, post };
}

const bookLoads = (get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/books/{bookId}').length;

async function typeName(page: ReturnType<typeof mount>, name: string) {
  (page.getComponent('[data-test="lend-borrower"]') as VueWrapper).vm.$emit('update:modelValue', name);
  await flushPromises();
}

describe('BookDetailPage lending', () => {
  it('lends the first free copy from the header, then reloads and says so', async () => {
    const { page, get, post } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') }), copy(6)]);
    await flushPromises();

    await page.get('[data-test="lend"]').trigger('click');
    await flushPromises();
    expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(1);

    await typeName(page, 'Ann');
    const before = bookLoads(get);
    await page.get('[data-test="lend-confirm"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({
      body: expect.objectContaining({ copyIds: [6], borrowerName: 'Ann' }),
    }));
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.get('[data-test="notice"]').text()).toContain('Lent to Ann');
  });

  it('lets Lend add a copy of another book, lent in one loan with this one', async () => {
    const { page, get, post } = await mountPage([copy(6)]);
    get.mockImplementation((path: string) => Promise.resolve(
      path === '/api/books/{bookId}' ? answer(200, bookWith([copy(6)]))
        : path === '/api/loans/lendable'
          ? answer(200, [{
            bookId: 2, title: 'Eric', author: 'Terry Pratchett',
            copies: [{ copyId: 20, editionLabel: 'hardback', condition: 'Fine', number: 1, label: null }],
          }])
          : answer(200, [])));
    await flushPromises();

    await page.get('[data-test="lend"]').trigger('click');
    await flushPromises();
    const search = page.getComponent('[data-test="lend-search"]') as VueWrapper;
    expect(search.text()).toContain('Add another book');
    expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(1);

    await typeName(page, 'Ann');
    vi.useFakeTimers();
    search.vm.$emit('update:search', 'Eric');
    await vi.advanceTimersByTimeAsync(250);
    vi.useRealTimers();
    await flushPromises();
    search.vm.$emit('update:modelValue', 20);
    await flushPromises();
    expect(page.findAll('[data-test="lend-entry"]').map((e) => e.text())).toEqual([
      expect.stringContaining('Mort — Hardcover · Copy 1'),
      expect.stringContaining('Eric — hardback (Fine)'),
    ]);
    expect(page.get('[data-test="lend-confirm"]').text()).toBe('Lend 2 books');

    await page.get('[data-test="lend-confirm"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
    expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({
      body: expect.objectContaining({ copyIds: [6, 20], borrowerName: 'Ann' }),
    }));
  });

  it('offers Lend on a free copy only, seeded with that copy', async () => {
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') }), copy(6), copy(7)]);
    await flushPromises();

    const buttons = page.findAll('[data-test="lend-copy"]');
    expect(buttons).toHaveLength(2);

    await buttons[1]!.trigger('click');
    await flushPromises();
    expect(page.get('[data-test="lend-entry"]').text()).toContain('Copy 3');
  });

  it('offers no Lend on a removed copy', async () => {
    const { page } = await mountPage([removedCopy]);
    await flushPromises();

    expect(page.find('[data-test="lend"]').exists()).toBe(false);
    expect(page.find('[data-test="lend-copy"]').exists()).toBe(false);
  });

  it('replaces the header Lend with who has the copies when every owned copy is out', async () => {
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Ann') }), copy(6, { openLoan: loan(2, 'Bob') }), copy(7, { openLoan: loan(3, 'Ann') })]);
    await flushPromises();

    expect(page.find('[data-test="lend"]').exists()).toBe(false);
    expect(page.get('[data-test="lent-to"]').text()).toBe('Lent to Ann, Bob');
  });

  it('marks one loan returned and reloads', async () => {
    const { page, get, post } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') })]);
    await flushPromises();

    const before = bookLoads(get);
    await page.get('[data-test="return-loan"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/loans/{loanId}/return', { params: { path: { loanId: 1 } } });
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.get('[data-test="notice"]').text()).toContain('Marked returned');
  });

  it('shows the rule when a return is refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'The loan has already been returned.' }));
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') })], post);
    await flushPromises();

    await page.get('[data-test="return-loan"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('already been returned');
  });

  it('says the loan is gone when a return finds no loan', async () => {
    const post = vi.fn().mockResolvedValue(answer(404, { title: 'Not found', status: 404, detail: 'Loan 1 not found.' }));
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') })], post);
    await flushPromises();

    await page.get('[data-test="return-loan"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('That loan no longer exists');
  });

  it('says the loan is gone when Return all finds no loan', async () => {
    const post = vi.fn().mockResolvedValue(answer(404, { title: 'Not found', status: 404, detail: 'Loan 1 not found.' }));
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') })], post);
    await flushPromises();

    await page.get('[data-test="return-all"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="edit-error"]').text()).toContain('That loan no longer exists');
  });

  it('sends one return when Mark returned is tapped twice, and disables Return all meanwhile', async () => {
    let finish: (value: unknown) => void = () => {};
    const post = vi.fn().mockReturnValue(new Promise((resolve) => { finish = resolve; }));
    const { page } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') }), copy(6, { openLoan: loan(2, 'Ann') })], post);
    await flushPromises();

    const button = page.get('[data-test="return-loan"]');
    void button.trigger('click');
    void button.trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(1);
    expect(page.get('[data-test="return-all"]').attributes('disabled')).toBeDefined();

    finish(answer(204, undefined));
    await flushPromises();
    expect(page.get('[data-test="return-all"]').attributes('disabled')).toBeUndefined();
  });

  it('returns every loan one after another, then reloads once', async () => {
    const { page, get, post } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') }), copy(6, { openLoan: loan(2, 'Ann') }), copy(7)]);
    await flushPromises();

    const before = bookLoads(get);
    await page.get('[data-test="return-all"]').trigger('click');
    await flushPromises();

    expect(post.mock.calls.map(([path, init]) => [path, init])).toEqual([
      ['/api/loans/{loanId}/return', { params: { path: { loanId: 1 } } }],
      ['/api/loans/{loanId}/return', { params: { path: { loanId: 2 } } }],
    ]);
    expect(bookLoads(get)).toBe(before + 1);
    expect(page.get('[data-test="notice"]').text()).toContain('2 copies marked returned');
  });

  it('stops at the first refused return, shows it and still reloads once', async () => {
    const post = vi.fn().mockResolvedValueOnce(answer(204, undefined)).mockResolvedValueOnce(answer(409, { detail: 'The loan has already been returned.' }));
    const { page, get } = await mountPage([copy(4, { openLoan: loan(1, 'Sam') }), copy(6, { openLoan: loan(2, 'Ann') }), copy(7, { openLoan: loan(3, 'Bob') })], post);
    await flushPromises();

    const before = bookLoads(get);
    await page.get('[data-test="return-all"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledTimes(2);
    expect(page.get('[data-test="edit-error"]').text()).toContain('already been returned');
    expect(page.find('[data-test="notice"]').exists()).toBe(false);
    expect(bookLoads(get)).toBe(before + 1);
  });

  it('offers no Return all when nothing is on loan', async () => {
    const { page } = await mountPage([copy(4)]);
    await flushPromises();

    expect(page.find('[data-test="return-all"]').exists()).toBe(false);
    expect(page.find('[data-test="return-loan"]').exists()).toBe(false);
  });
});
