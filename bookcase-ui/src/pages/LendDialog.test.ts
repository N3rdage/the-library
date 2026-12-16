import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import LendDialog from './LendDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

// jsdom has no visualViewport or ResizeObserver, which the menu overlay reads when it opens.
vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

const copies = [{ copyId: 4, label: 'Copy 1' }, { copyId: 6, label: 'Copy 2' }];

function open(post = vi.fn().mockResolvedValue(answer(204, undefined)), get = vi.fn().mockResolvedValue(answer(200, ['Ann', 'Andy']))) {
  const page = mount(LendDialog, {
    props: { copies, initialCopyId: 4, modelValue: true, client: { GET: get, POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, post, get };
}

// The combobox is driven through its component, as a menu cannot be opened inline.
async function typeName(page: ReturnType<typeof mount>, name: string) {
  const box = borrowerBox(page);
  box.vm.$emit('update:search', name);
  box.vm.$emit('update:modelValue', name);
  await flushPromises();
}

const borrowerBox = (page: ReturnType<typeof mount>) => page.get('[data-test="lend-borrower"]').getComponent({ name: 'VCombobox' }) as VueWrapper;

const confirm = (page: ReturnType<typeof mount>) => page.get('[data-test="lend-confirm"]');

describe('LendDialog', () => {
  it('starts with the seeded copy and today, and needs a name', async () => {
    const { page } = open();
    await flushPromises();

    expect(page.findAll('[data-test="lend-entry"]').map((c) => c.text())).toEqual([expect.stringContaining('Copy 1')]);
    expect((page.get('[data-test="lend-date"] input').element as HTMLInputElement).value).toBe(today());
    expect(confirm(page).attributes('disabled')).toBeDefined();

    await typeName(page, 'Ann');
    expect(confirm(page).attributes('disabled')).toBeUndefined();
  });

  it('stays disabled for a blank name, no lent-on date or no copy', async () => {
    const { page } = open();
    await typeName(page, '   ');
    expect(confirm(page).attributes('disabled')).toBeDefined();

    await typeName(page, 'Ann');
    await page.get('[data-test="lend-date"] input').setValue('');
    expect(confirm(page).attributes('disabled')).toBeDefined();

    await page.get('[data-test="lend-date"] input').setValue('2026-03-09');
    await page.get('[data-test="lend-entry-remove"]').trigger('click');
    expect(page.text()).toContain('Add at least one copy to lend.');
    expect(confirm(page).attributes('disabled')).toBeDefined();
  });

  it('posts the copies, trimmed name and dates, then closes with the message', async () => {
    const { page, post } = open();
    await typeName(page, '  Ann ');
    await page.get('[data-test="lend-date"] input').setValue('2026-03-09');
    await page.get('[data-test="lend-due"] input').setValue('2026-04-01');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/loans', {
      body: { copyIds: [4], borrowerName: 'Ann', lentOn: '2026-03-09', dueOn: '2026-04-01' },
    });
    expect(page.emitted('lent')).toEqual([['Lent to Ann']]);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('sends a blank due date as null', async () => {
    const { page, post } = open();
    await typeName(page, 'Ann');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({
      body: expect.objectContaining({ lentOn: today(), dueOn: null }),
    }));
  });

  it('adds another free copy of the book and lends both', async () => {
    const { page, post } = open();
    await typeName(page, 'Ann');
    (page.getComponent('[data-test="lend-add"]') as VueWrapper).vm.$emit('update:modelValue', 6);
    await flushPromises();

    expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(2);
    expect(confirm(page).text()).toBe('Lend 2 copies');
    expect(page.find('[data-test="lend-add"]').exists()).toBe(false);

    await confirm(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({
      body: expect.objectContaining({ copyIds: [4, 6] }),
    }));
    expect(page.emitted('lent')).toEqual([['2 copies lent to Ann']]);
  });

  it('shows nothing chosen in the add-a-copy select after a copy is added', async () => {
    const page = mount(LendDialog, {
      props: { copies: [...copies, { copyId: 9, label: 'Copy 3' }], initialCopyId: 4, modelValue: true, client: { GET: vi.fn(), POST: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    (page.getComponent('[data-test="lend-add"]') as VueWrapper).vm.$emit('update:modelValue', 6);
    await flushPromises();

    expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(2);
    expect(page.findAll('[data-test="lend-add"] .v-select__selection')).toHaveLength(0);
    expect((page.get('[data-test="lend-add"] input').element as HTMLInputElement).value).toBe('');
  });

  it('suggests borrowers for what is typed', async () => {
    vi.useFakeTimers();
    try {
      const { page, get } = open();
      await typeName(page, 'An');
      await vi.advanceTimersByTimeAsync(300);
      await flushPromises();

      expect(get).toHaveBeenCalledWith('/api/loans/borrowers', { params: { query: { prefix: 'An' } } });
      expect((borrowerBox(page).vm.$props as { items: string[] }).items).toEqual(['Ann', 'Andy']);
    } finally {
      vi.useRealTimers();
    }
  });

  it('stays open and shows the rule the server refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'A copy that is already lent out cannot be lent again.' }));
    const { page } = open(post);
    await typeName(page, 'Ann');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('already lent');
    expect(page.emitted('lent')).toBeUndefined();
    expect(page.emitted('update:modelValue')).toBeUndefined();
  });

  it('shows the first problem of a refused body', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { borrowerName: ["A borrower's name is required."] } }));
    const { page } = open(post);
    await typeName(page, 'Ann');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain("borrower's name is required");
  });

  describe('searching by title', () => {
    const books = [
      {
        bookId: 1, title: 'Dune', author: 'Frank Herbert',
        copies: [
          { copyId: 4, editionLabel: '1st ed. paperback', condition: 'VeryGood', number: 1, label: 'signed' },
          { copyId: 8, editionLabel: '2nd ed. hardback', condition: 'Fine', number: 2, label: null },
        ],
      },
    ];

    function openSearch(post = vi.fn().mockResolvedValue(answer(204, undefined)), attachTo?: HTMLElement) {
      const get = vi.fn((path: string) => Promise.resolve(path === '/api/loans/lendable' ? answer(200, books) : answer(200, [])));
      const page = mount(LendDialog, {
        attachTo,
        props: { copies: [], initialCopyId: null, searchable: true, modelValue: true, client: { GET: get, POST: post } as never },
        global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
      });
      return { page, post, get };
    }

    const search = (page: ReturnType<typeof mount>) => page.getComponent('[data-test="lend-search"]') as VueWrapper;

    async function find(page: ReturnType<typeof mount>, text: string) {
      vi.useFakeTimers();
      search(page).vm.$emit('update:search', text);
      await vi.advanceTimersByTimeAsync(250);
      vi.useRealTimers();
      await flushPromises();
    }

    const items = (page: ReturnType<typeof mount>) => (search(page).props() as { items: { copyId: number; label: string }[] }).items
      .map(({ copyId, label }) => ({ copyId, label }));

    const lendableCalls =(get: ReturnType<typeof vi.fn>) => get.mock.calls.filter(([path]) => path === '/api/loans/lendable');

    it('is absent unless the dialog is searchable', () => {
      const { page } = open();

      expect(page.find('[data-test="lend-search"]').exists()).toBe(false);
    });

    it('starts empty and asks for a book', () => {
      const { page } = openSearch();

      expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(0);
      expect(page.text()).toContain('Add at least one book to lend.');
    });

    it('asks nothing for fewer than two characters, then once for the text typed', async () => {
      const { page, get } = openSearch();

      await find(page, 'D');
      expect(lendableCalls(get)).toHaveLength(0);

      await find(page, ' Du ');
      expect(lendableCalls(get)).toEqual([['/api/loans/lendable', { params: { query: { query: 'Du' } } }]]);
      expect(items(page)).toEqual([
        { copyId: 4, label: 'Dune — 1st ed. paperback (Very Good, signed)' },
        { copyId: 8, label: 'Dune — 2nd ed. hardback (Fine, Copy 2)' },
      ]);
    });

    it('tags unlabelled copies with the number the server gives them', async () => {
      const { page, get } = openSearch();
      get.mockImplementation((path: string) => Promise.resolve(path === '/api/loans/lendable'
        ? answer(200, [{
          bookId: 2, title: 'Mort', author: 'Terry Pratchett',
          copies: [
            { copyId: 12, editionLabel: 'paperback', condition: 'Fine', number: 2, label: null },
            { copyId: 9, editionLabel: 'paperback', condition: 'Fine', number: 1, label: null },
            { copyId: 15, editionLabel: 'paperback', condition: 'Fine', number: 3, label: 'signed' },
          ],
        }, {
          bookId: 3, title: 'Eric', author: 'Terry Pratchett',
          copies: [{ copyId: 20, editionLabel: 'hardback', condition: 'Fine', number: 1, label: null }],
        }, {
          bookId: 4, title: 'Sourcery', author: 'Terry Pratchett',
          copies: [{ copyId: 30, editionLabel: 'hardback', condition: 'Fine', number: 2, label: null }],
        }])
        : answer(200, [])));

      await find(page, 'Mo');

      expect(items(page)).toEqual([
        { copyId: 12, label: 'Mort — paperback (Fine, Copy 2)' },
        { copyId: 9, label: 'Mort — paperback (Fine, Copy 1)' },
        { copyId: 15, label: 'Mort — paperback (Fine, signed)' },
        { copyId: 20, label: 'Eric — hardback (Fine)' },
        { copyId: 30, label: 'Sourcery — hardback (Fine, Copy 2)' },
      ]);
    });

    it('drops an answer for text that has since changed', async () => {
      const { page, get } = openSearch();
      let release: (value: ReturnType<typeof answer>) => void = () => undefined;
      get.mockImplementationOnce(() => new Promise((resolve) => { release = resolve; }));
      vi.useFakeTimers();
      search(page).vm.$emit('update:search', 'Du');
      await vi.advanceTimersByTimeAsync(250);
      search(page).vm.$emit('update:search', 'Dun');
      vi.useRealTimers();
      release(answer(200, books));
      await flushPromises();

      expect(lendableCalls(get)).toHaveLength(1);
      expect(items(page)).toEqual([]);
    });

    it('adds the chosen copy under its book title and lends it', async () => {
      const { page, post } = openSearch();
      await typeName(page, 'Ann');
      await find(page, 'Dune');
      search(page).vm.$emit('update:modelValue', 8);
      await flushPromises();

      expect(page.findAll('[data-test="lend-entry"]').map((c) => c.text())).toEqual([expect.stringContaining('Dune — 2nd ed. hardback (Fine, Copy 2)')]);
      expect(items(page)).toEqual([]);

      await confirm(page).trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({ body: expect.objectContaining({ copyIds: [8] }) }));
      expect(page.emitted('lent')).toEqual([['Lent to Ann']]);
    });

    it('leaves out copies already listed and lends several', async () => {
      const { page, post } = openSearch();
      await typeName(page, 'Ann');
      await find(page, 'Dune');
      search(page).vm.$emit('update:modelValue', 4);
      await flushPromises();
      await find(page, 'Dune');

      expect(items(page)).toEqual([{ copyId: 8, label: 'Dune — 2nd ed. hardback (Fine, Copy 2)' }]);
      search(page).vm.$emit('update:modelValue', 8);
      await flushPromises();
      expect(confirm(page).text()).toBe('Lend 2 copies');

      await confirm(page).trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({ body: expect.objectContaining({ copyIds: [4, 8] }) }));
    });

    describe('with the page book', () => {
      const other = [
        { bookId: 7, title: 'Mort', author: 'Terry Pratchett', copies: [{ copyId: 20, editionLabel: 'paperback', condition: 'Fine', number: 1, label: null }] },
        { bookId: 1, title: 'Dune', author: 'Frank Herbert', copies: [{ copyId: 8, editionLabel: '2nd ed. hardback', condition: 'Fine', number: 2, label: null }] },
      ];

      function openBook() {
        const get = vi.fn((path: string) => Promise.resolve(path === '/api/loans/lendable' ? answer(200, other) : answer(200, [])));
        const post = vi.fn().mockResolvedValue(answer(204, undefined));
        const page = mount(LendDialog, {
          props: {
            copies: [{ copyId: 4, label: 'Paperback · Copy 1' }, { copyId: 5, label: 'Paperback · Copy 2' }],
            initialCopyId: 4, searchable: true, bookId: 1, bookTitle: 'Dune', modelValue: true, client: { GET: get, POST: post } as never,
          },
          global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
        });
        return { page, post };
      }

      const entries = (page: ReturnType<typeof mount>) => page.findAll('[data-test="lend-entry"]').map((c) => c.text().replace('Remove', '').trim());

      it('keeps the plain labels and says copies while every copy is of the page book', async () => {
        const { page } = openBook();
        await typeName(page, 'Ann');
        await find(page, 'Dune');
        search(page).vm.$emit('update:modelValue', 8);
        (page.getComponent('[data-test="lend-add"]') as VueWrapper).vm.$emit('update:modelValue', 5);
        await flushPromises();

        expect(entries(page)).toEqual(['Paperback · Copy 1', 'Dune — 2nd ed. hardback (Fine, Copy 2)', 'Paperback · Copy 2']);
        expect(page.get('[data-test="lend-entry"]').element.parentElement?.textContent).toContain('3 copies');
        expect(confirm(page).text()).toBe('Lend 3 copies');
      });

      it('names the page book on its rows and says books once another book is chosen', async () => {
        const { page, post } = openBook();
        await typeName(page, 'Ann');
        await find(page, 'Mo');
        search(page).vm.$emit('update:modelValue', 20);
        await flushPromises();

        expect(entries(page)).toEqual(['Dune — Paperback · Copy 1', 'Mort — paperback (Fine)']);
        expect(page.get('[data-test="lend-entry"]').element.parentElement?.textContent).toContain('2 books');
        expect(confirm(page).text()).toBe('Lend 2 books');

        await confirm(page).trigger('click');
        await flushPromises();

        expect(post).toHaveBeenCalledWith('/api/loans', expect.objectContaining({ body: expect.objectContaining({ copyIds: [4, 20] }) }));
        expect(page.emitted('lent')).toEqual([['2 books lent to Ann']]);
      });
    });

    it('empties the search box once a book is picked, searches nothing more, and does not offer the copy again', async () => {
      const { page, get } = openSearch(undefined, document.body);
      const input = page.get('[data-test="lend-search"] input');
      await page.get('[data-test="lend-search"] .v-field').trigger('mousedown');
      vi.useFakeTimers();
      await input.setValue('Dune');
      await vi.advanceTimersByTimeAsync(250);
      vi.useRealTimers();
      await flushPromises();
      const options = Array.from(document.body.querySelectorAll<HTMLElement>('.v-list-item'));
      expect(options).toHaveLength(2);
      vi.useFakeTimers();
      options[1]?.click();
      await vi.advanceTimersByTimeAsync(300);
      vi.useRealTimers();
      await flushPromises();

      expect(page.findAll('[data-test="lend-entry"]')).toHaveLength(1);
      expect((input.element as HTMLInputElement).value).toBe('');
      expect(lendableCalls(get)).toHaveLength(1);
      expect(items(page)).toEqual([]);

      vi.useFakeTimers();
      await input.setValue('Dune');
      await vi.advanceTimersByTimeAsync(250);
      vi.useRealTimers();
      await flushPromises();
      expect(items(page)).toEqual([{ copyId: 4, label: 'Dune — 1st ed. paperback (Very Good, signed)' }]);
    });
  });
});
