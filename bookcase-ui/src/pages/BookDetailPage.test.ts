import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import type { VueWrapper } from '@vue/test-utils';
import { createMemoryHistory } from 'vue-router';
import { createBookcaseRouter } from '../router';
import SuggestField from './SuggestField.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

// The combobox is driven through its component, as its input is not wired in jsdom.
async function typeTag(page: VueWrapper, text: string) {
  page.get('[data-test="tags"]').getComponent({ name: 'VCombobox' }).vm.$emit('update:modelValue', text);
  await flushPromises();
}

type Found = { vm: { $emit: (event: string, ...args: unknown[]) => void }; props: (key: string) => unknown };

function comp(page: VueWrapper, selector: string): Found {
  return page.getComponent(selector) as unknown as Found;
}

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const book = {
  id: 9,
  title: 'Mort',
  category: 'Fiction',
  status: 'Read',
  rating: 4,
  notes: 'Lent twice.',
  coverUrl: 'https://covers.example/mort.jpg',
  dateAdded: '2026-01-02T00:00:00Z',
  works: [
    {
      id: 3,
      title: 'Mort',
      subtitle: 'A Discworld Novel',
      authorName: 'Terry Pratchett',
      leadAuthorId: 5,
      firstPublishedDisplay: '1987',
      genres: ['Fantasy'],
      synopsis: { text: 'Death takes an apprentice.', source: 'OpenLibrary' },
    },
  ],
  editions: [
    {
      id: 11,
      isbn: '9780552131063',
      format: 'MassMarketPaperback',
      formatDisplay: 'Mass market paperback',
      publisher: 'Corgi',
      datePrintedDisplay: 'Oct 1987',
      coverUrl: null,
      isUserSupplied: false,
      editionNumber: 2,
      copies: [
        { id: 21, condition: 'VeryGood', dateAcquired: null, notes: null, openLoan: { loanId: 31, borrowerName: 'Ada', lentOn: '2026-03-01', dueOn: '2099-04-01' }, disposition: 'Owned', removedOn: null, removalNote: null, label: 'Blue', isOwned: true },
        { id: 23, condition: 'Fair', dateAcquired: null, notes: null, openLoan: null, disposition: 'Donated', removedOn: '2026-05-06', removalNote: 'Given to the school fair', label: null, isOwned: false },
      ],
    },
  ],
  tags: [{ id: 1, name: 'discworld' }],
  series: { id: 4, name: 'Discworld', type: 'Series', orderLabel: '4' },
  synopsis: { text: 'Book-level words.', source: 'Manual' },
};

// Unmounting clears VImg's size-poll timer, which otherwise can fire after the
// test environment is torn down ("window is not defined").
enableAutoUnmount(afterEach);

// The library list is a page of this app: an in-app link to its route.
function expectLibraryLink(page: ReturnType<typeof mountPage>) {
  const link = page.get('[data-test="library-link"]');
  expect(link.attributes('href')).toBe('/library');
  expect(link.attributes('aria-label')).toBeUndefined();
  expect(link.text()).toBe('Library');
  expect(link.find('.v-icon').exists()).toBe(false);
}

type Mock = ReturnType<typeof vi.fn>;

function mountPage(get: Mock, others: { put?: Mock; post?: Mock; del?: Mock } = {}) {
  return mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: others.put, POST: others.post, DELETE: others.del } as never },
    global: { plugins: [createBookcaseVuetify(), createBookcaseRouter(createMemoryHistory())] },
  });
}

afterEach(() => vi.useRealTimers());

async function loaded(others: { put?: Mock; post?: Mock; del?: Mock } = {}, get?: Mock) {
  const page = mountPage(get ?? vi.fn().mockResolvedValue(answer(200, book)), others);
  await flushPromises();
  for (const toggle of page.findAll('[data-test="copies-toggle"]')) await toggle.trigger('click');
  return page;
}

describe('BookDetailPage', () => {
  it('shows the book, its works, editions, an open loan and a removed copy', async () => {
    const get = vi.fn().mockResolvedValue(answer(200, book));
    const page = mountPage(get);
    expect(page.find('[data-test="loading"]').exists()).toBe(true);
    await flushPromises();

    expect(get).toHaveBeenCalledWith('/api/books/{bookId}', { params: { path: { bookId: 9 } } });
    expect(page.get('[data-test="title"]').text()).toBe('Mort');
    expect(page.get('[data-test="series"]').text()).toContain('Discworld (#4)');
    expect(page.get('[data-test="series"]').attributes('href')).toBe('/series/4');
    expect(page.get('[data-test="status"]').text()).toContain('Read');
    expect((page.get('[data-test="notes-input"] textarea').element as HTMLTextAreaElement).value).toBe('Lent twice.');
    expect(page.get('[data-test="tags"]').text()).toContain('discworld');
    expect(page.get('[data-test="book-synopsis"]').text()).toContain('Book-level words.');
    expect(page.get('[data-test="work"]').text()).toContain('First published: 1987');
    expect(page.get('[data-test="work-synopsis"]').text()).toContain('Source: Open Library');
    const authorLink = page.get('[data-test="author-link"]');
    expect(authorLink.attributes('href')).toBe('/authors/5');
    expect(authorLink.attributes('aria-label')).toBeUndefined();
    expect(authorLink.text()).toBe('Terry Pratchett');
    expect(authorLink.find('.v-icon').exists()).toBe(false);
    expectLibraryLink(page);
    expect(page.get('[data-test="edition"]').text()).toContain('2nd ed.');
    expect(page.get('[data-test="edition"]').text()).toContain('9780552131063');
    expect(page.get('[data-test="editions-summary"]').text()).toBe('1 edition · 1 copy · 1 removed');
    expect(page.get('[data-test="editions-summary"]').classes()).toContain('card-count');
    expect(comp(page, '[data-test="status"]').props('column')).toBe(true);
    expect(page.get('[data-test="title"]').classes()).toContain('book-title');

    // Copies start folded under a toggle that counts them, as in Blazor.
    const toggle = page.get('[data-test="copies-toggle"]');
    expect(toggle.text()).toBe('1 copy · 1 lent · 1 removed');
    expect(toggle.attributes('aria-expanded')).toBe('false');
    expect(page.find('[data-test="copy"]').exists()).toBe(false);
    expect(page.find('[data-test="add-copy"]').exists()).toBe(false);
    await toggle.trigger('click');
    expect(toggle.attributes('aria-expanded')).toBe('true');

    expect(page.get('[data-test="copy"]').text()).toContain('Very Good');
    expect(page.get('[data-test="loan"]').text()).toContain('Lent to Ada since 1 Mar 2026');
    expect(page.get('[data-test="loan"]').text()).toContain('due 1 Apr 2099');
    const removed = page.get('[data-test="removed-copy"]').text();
    expect(removed).toContain('Removed: Donated · 6 May 2026');
    expect(removed).toContain('Given to the school fair');
    expect(page.findAll('[data-test="copy"]')).toHaveLength(1);
  });

  it('says so when there is no such book', async () => {
    const page = mountPage(vi.fn().mockResolvedValue(answer(404, { status: 404 })));
    await flushPromises();

    expect(page.get('[data-test="not-found"]').text()).toContain('No book with ID 9 exists.');
    expect(page.find('[data-test="title"]').exists()).toBe(false);
    expectLibraryLink(page);
  });

  it('shows an error, and loads again on retry', async () => {
    const get = vi.fn().mockResolvedValueOnce(answer(500, {})).mockResolvedValueOnce(answer(200, book));
    const page = mountPage(get);
    await flushPromises();

    expect(page.get('[data-test="failed"]').text()).toContain('The server answered 500.');

    await page.get('[data-test="retry"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="title"]').text()).toBe('Mort');
  });

  it('shows an error when the server cannot be reached', async () => {
    const page = mountPage(vi.fn().mockRejectedValue(new TypeError('offline')));
    await flushPromises();

    expect(page.get('[data-test="failed"]').text()).toContain('Could not reach the server');
  });

  it('shows a loan past its due date as overdue, and one not yet due as due', async () => {
    const overdueBook = {
      ...book,
      editions: [{
        ...book.editions[0]!,
        copies: [{ ...book.editions[0]!.copies[0], openLoan: { loanId: 31, borrowerName: 'Ada', lentOn: '2020-01-01', dueOn: '2020-02-01' } }],
      }],
    };
    const overdue = await loaded({}, vi.fn().mockResolvedValue(answer(200, overdueBook)));
    expect(overdue.get('[data-test="loan"]').text()).toContain('overdue, due 1 Feb 2020');

    const notYet = await loaded();
    expect(notYet.get('[data-test="loan"]').text()).not.toContain('overdue');
    expect(notYet.get('[data-test="loan"]').text()).toContain('due 1 Apr 2099');
  });

  describe('editing', () => {
    const ok = () => vi.fn().mockResolvedValue(answer(204, undefined));

    it('rates the book and keeps the new rating', async () => {
      const put = ok();
      const page = await loaded({ put });

      comp(page, '[data-test="rating"]').vm.$emit('update:modelValue', 5);
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/rating', { params: { path: { bookId: 9 } }, body: { rating: 5 } });
      expect(comp(page, '[data-test="rating"]').props('modelValue')).toBe(5);
    });

    it('puts the old rating back and says so when the save fails', async () => {
      const put = vi.fn().mockResolvedValue(answer(500, {}));
      const page = await loaded({ put });

      comp(page, '[data-test="rating"]').vm.$emit('update:modelValue', 1);
      await flushPromises();

      expect(comp(page, '[data-test="rating"]').props('modelValue')).toBe(4);
      expect(page.get('[data-test="edit-error"]').text()).toContain('Could not save the rating');
    });

    it('changes the status', async () => {
      const put = ok();
      const page = await loaded({ put });

      comp(page, '[data-test="status"]').vm.$emit('update:modelValue', 'Reading');
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/status', { params: { path: { bookId: 9 } }, body: { status: 'Reading' } });
      expect(comp(page, '[data-test="status"]').props('modelValue')).toBe('Reading');
    });

    it('shows the four statuses as chips, the current one selected, and a tap saves it', async () => {
      const put = ok();
      const page = await loaded({ put });

      expect(page.findAll('[data-test="status"] .v-chip').map((chip) => chip.text())).toEqual(['Unread', 'Reading', 'Read', 'Reference']);
      expect(page.get('[data-test="status-Read"]').attributes('aria-pressed')).toBe('true');
      expect(page.get('[data-test="status-Reading"]').attributes('aria-pressed')).toBe('false');

      await page.get('[data-test="status-Reading"]').trigger('click');
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/status', { params: { path: { bookId: 9 } }, body: { status: 'Reading' } });
      expect(page.get('[data-test="status-Reading"]').attributes('aria-pressed')).toBe('true');
    });

    it('draws the current status solid in its colour and the others outlined, as toggle buttons rather than radios', async () => {
      const page = await loaded();

      const read = page.get('[data-test="status-Read"]');
      expect(read.classes()).toContain('v-chip--variant-flat');
      expect(read.classes()).toContain('bg-success');
      expect(page.get('[data-test="status-Unread"]').classes()).toContain('v-chip--variant-outlined');
      expect(page.find('[role="radiogroup"]').exists()).toBe(false);
      expect(page.find('[role="radio"]').exists()).toBe(false);
      expect(page.get('[data-test="status"]').attributes('role')).toBe('group');
    });

    it('reverts the status and shows an error when the server cannot be reached', async () => {
      const page = await loaded({ put: vi.fn().mockRejectedValue(new TypeError('offline')) });

      comp(page, '[data-test="status"]').vm.$emit('update:modelValue', 'Unread');
      await flushPromises();

      expect(comp(page, '[data-test="status"]').props('modelValue')).toBe('Read');
      expect(page.get('[data-test="edit-error"]').text()).toContain('Check your connection');
    });

    it('saves edited notes 800 ms after the last keystroke, showing unsaved then saved', async () => {
      const put = ok();
      const page = await loaded({ put });
      const state = () => page.get('[data-test="notes-state"]').text();
      expect(state()).toContain('saved');
      expect(state()).not.toContain('unsaved');

      vi.useFakeTimers();
      try {
        await page.get('[data-test="notes-input"] textarea').setValue('Lent three');
        await vi.advanceTimersByTimeAsync(500);
        await page.get('[data-test="notes-input"] textarea').setValue('Lent three times.');
        expect(state()).toContain('unsaved');
        await vi.advanceTimersByTimeAsync(500);
        expect(put).not.toHaveBeenCalled();

        await vi.advanceTimersByTimeAsync(300);
      } finally {
        vi.useRealTimers();
      }
      await flushPromises();

      expect(put).toHaveBeenCalledTimes(1);
      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Lent three times.' } });
      expect(state()).not.toContain('unsaved');
    });

    it('saves edited notes at once when the box loses focus', async () => {
      const put = ok();
      const page = await loaded({ put });

      await page.get('[data-test="notes-input"] textarea').setValue('Lent three times.');
      await page.get('[data-test="notes-input"] textarea').trigger('blur');
      await flushPromises();

      expect(put).toHaveBeenCalledTimes(1);
      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Lent three times.' } });
    });

    it('keeps the notes unsaved when the save fails', async () => {
      const page = await loaded({ put: vi.fn().mockResolvedValue(answer(500, {})) });

      await page.get('[data-test="notes-input"] textarea').setValue('x');
      await page.get('[data-test="notes-input"] textarea').trigger('blur');
      await flushPromises();

      expect(page.get('[data-test="notes-state"]').text()).toContain('unsaved');
      expect(page.get('[data-test="edit-error"]').text()).toContain('Could not save the notes');
    });

    it('saves dirty notes when the page is left', async () => {
      const put = ok();
      const page = await loaded({ put });

      await page.get('[data-test="notes-input"] textarea').setValue('Unsaved');
      page.unmount();

      expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Unsaved' } });
    });

    it('does not save clean notes when the page is left', async () => {
      const put = ok();
      const page = await loaded({ put });

      page.unmount();

      expect(put).not.toHaveBeenCalled();
    });

    it('adds a tag with the name the server stored, keeping the chips sorted by name', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, { id: 2, name: 'adventure' }));
      const page = await loaded({ post });

      await typeTag(page, 'Adventure');
      await page.get('[data-test="tag-add"]').trigger('click');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/books/{bookId}/tags', { params: { path: { bookId: 9 } }, body: { name: 'Adventure' } });
      expect(page.findAll('[data-test="tag"]').map((c) => c.text())).toEqual(['adventure', 'discworld']);
    });

    it('adds a clicked suggestion once and leaves the box empty', async () => {
      vi.stubGlobal('visualViewport', { width: 1024, height: 768, addEventListener: vi.fn(), removeEventListener: vi.fn() });
      vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
      const get = vi.fn().mockImplementation((path: string) =>
        Promise.resolve(path === '/api/tags/suggestions' ? answer(200, ['adventure']) : answer(200, book)));
      const post = vi.fn().mockResolvedValue(answer(200, { id: 2, name: 'adventure' }));
      const page = mountPage(get, { post });
      await flushPromises();
      const box = page.get('[data-test="tags"]').getComponent({ name: 'VCombobox' });

      box.vm.$emit('update:search', 'adv');
      await vi.waitFor(() => expect((box.vm.$props as { items: string[] }).items).toEqual(['adventure']));
      await box.get('input').trigger('focus');
      await box.get('input').trigger('mousedown');
      const item = await vi.waitFor(() => {
        const found = Array.from(document.body.querySelectorAll<HTMLElement>('.v-list-item')).find((e) => e.textContent?.includes('adventure'));
        expect(found).toBeTruthy();
        return found as HTMLElement;
      });
      get.mockClear();
      item.click();
      await flushPromises();
      await new Promise((resolve) => setTimeout(resolve, 400));
      await flushPromises();

      // Vuetify's own select must not echo the picked text back after the box is emptied.
      const emitted = (page.getComponent(SuggestField).emitted('update:modelValue') ?? []).map((args) => args[0]);
      expect(emitted.filter((value) => value === 'adventure')).toHaveLength(1);
      expect(emitted.at(-1)).toBe('');
      expect(post).toHaveBeenCalledTimes(1);
      expect(post).toHaveBeenCalledWith('/api/books/{bookId}/tags', { params: { path: { bookId: 9 } }, body: { name: 'adventure' } });
      expect(box.get('input').element.value).toBe('');
      expect(get).not.toHaveBeenCalledWith('/api/tags/suggestions', expect.anything());
      page.unmount();
    });

    it('does not add a tag the book already has, whatever its casing', async () => {
      const post = vi.fn();
      const page = await loaded({ post });

      await typeTag(page, '  DiscWorld ');
      await page.get('[data-test="tag-add"]').trigger('click');
      await flushPromises();

      expect(post).not.toHaveBeenCalled();
      expect(page.findAll('[data-test="tag"]')).toHaveLength(1);
    });

    it('adds a suggested tag when it is picked', async () => {
      const post = vi.fn().mockResolvedValue(answer(200, { id: 5, name: 'disco' }));
      const page = mountPage(vi.fn().mockResolvedValue(answer(200, book)), { post });
      await flushPromises();

      page.getComponent(SuggestField).vm.$emit('commit', 'disco');
      await flushPromises();

      expect(post).toHaveBeenCalledWith('/api/books/{bookId}/tags', { params: { path: { bookId: 9 } }, body: { name: 'disco' } });
      expect(page.findAll('[data-test="tag"]').map((c) => c.text())).toEqual(['disco', 'discworld']);
    });

    it('hints how to add a tag', async () => {
      const page = await loaded();

      expect(page.get('[data-test="tags"]').text()).toContain('Press Enter or pick a suggestion');
    });

    it('shows an error and no chip when adding a tag fails',async () => {
      const page = await loaded({ post: vi.fn().mockResolvedValue(answer(404, {})) });

      await typeTag(page, 'new');
      await page.get('[data-test="tag-add"]').trigger('click');
      await flushPromises();

      expect(page.get('[data-test="edit-error"]').text()).toContain('Could not add the tag');
      expect(page.findAll('[data-test="tag"]')).toHaveLength(1);
    });

    it('removes a tag', async () => {
      const del = ok();
      const page = await loaded({ del });

      comp(page, '[data-test="tag"]').vm.$emit('click:close');
      await flushPromises();

      expect(del).toHaveBeenCalledWith('/api/books/{bookId}/tags/{tagId}', { params: { path: { bookId: 9, tagId: 1 } } });
      expect(page.findAll('[data-test="tag"]')).toHaveLength(0);
    });

    it('keeps the tag when removing it fails', async () => {
      const page = await loaded({ del: vi.fn().mockResolvedValue(answer(500, {})) });

      comp(page, '[data-test="tag"]').vm.$emit('click:close');
      await flushPromises();

      expect(page.findAll('[data-test="tag"]')).toHaveLength(1);
      expect(page.get('[data-test="edit-error"]').text()).toContain('Could not save the tag');
    });

    describe('when the book is gone (404 with the real problem body)', () => {
      const gone = () => vi.fn().mockResolvedValue(answer(404, { title: 'Not found', status: 404, detail: 'Book 9 not found.' }));
      const expectBookGone = (page: Awaited<ReturnType<typeof loaded>>) => {
        const text = page.get('[data-test="edit-error"]').text();
        expect(text).toBe('That book no longer exists.');
        expect(text).not.toContain('Book 9 not found');
      };

      it('says so for a rating', async () => {
        const page = await loaded({ put: gone() });
        comp(page, '[data-test="rating"]').vm.$emit('update:modelValue', 1);
        await flushPromises();
        expectBookGone(page);
      });

      it('says so for a status', async () => {
        const page = await loaded({ put: gone() });
        comp(page, '[data-test="status"]').vm.$emit('update:modelValue', 'Unread');
        await flushPromises();
        expectBookGone(page);
      });

      it('says so for notes', async () => {
        const page = await loaded({ put: gone() });
        await page.get('[data-test="notes-input"] textarea').setValue('x');
        await page.get('[data-test="notes-input"] textarea').trigger('blur');
        await flushPromises();
        expectBookGone(page);
      });

      it('says so for a tag removal', async () => {
        const page = await loaded({ del: gone() });
        comp(page, '[data-test="tag"]').vm.$emit('click:close');
        await flushPromises();
        expectBookGone(page);
      });
    });

    it('asks for tag suggestions after a pause in typing and leaves out tags the book has', async () => {
      vi.useFakeTimers();
      const get = vi.fn().mockImplementation((path: string) =>
        Promise.resolve(path === '/api/tags/suggestions' ? answer(200, ['discworld', 'disco']) : answer(200, book)));
      const page = mountPage(get);
      await flushPromises();

      const box = page.get('[data-test="tags"]').getComponent({ name: 'VCombobox' });
      box.vm.$emit('update:search', 'dis');
      await vi.advanceTimersByTimeAsync(100);
      expect(get).not.toHaveBeenCalledWith('/api/tags/suggestions', expect.anything());

      await vi.advanceTimersByTimeAsync(200);
      await flushPromises();

      expect(get).toHaveBeenCalledWith('/api/tags/suggestions', { params: { query: { q: 'dis' } } });
      expect((box.vm.$props as { items: string[] }).items).toEqual(['disco']);
    });
  });
});
