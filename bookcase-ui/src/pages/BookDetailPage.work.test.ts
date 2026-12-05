import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookDetailPage from './BookDetailPage.vue';
import { createMemoryHistory, createRouter } from 'vue-router';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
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
  coverUrl: null,
  dateAdded: '2026-01-02T00:00:00Z',
  works: [{ id: 3, title: 'Mort', subtitle: null, authorName: 'Terry Pratchett', leadAuthorId: null, firstPublishedDisplay: '1987', genres: [], synopsis: null }],
  editions: [],
  tags: [],
  series: null,
  synopsis: null,
};
const workForm = { id: 3, title: 'Mort', subtitle: null, authors: ['Terry Pratchett'], contributors: [], firstPublished: '1987', genreIds: [], synopsis: null };

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

function mountPage(opts: { put?: ReturnType<typeof vi.fn> } = {}) {
  const get = vi.fn<(path: string) => Promise<unknown>>((path) => Promise.resolve(
    path === '/api/books/{bookId}' ? answer(200, book)
      : path === '/api/works/{workId}/edit-form' ? answer(200, workForm)
        : answer(200, [])));
  const put = opts.put ?? vi.fn().mockResolvedValue(answer(204, undefined));
  const page = mount(BookDetailPage, {
    props: { id: '9', client: { GET: get, PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, get, put };
}

describe('BookDetailPage edit work', () => {
  it('opens the dialog for the work and refreshes in place after a save, keeping unsaved notes', async () => {
    const { page, get, put } = mountPage();
    await flushPromises();
    await page.get('[data-test="notes-input"] textarea').setValue('Typed since');

    await page.get('[data-test="edit-work"]').trigger('click');
    await flushPromises();
    expect(get).toHaveBeenCalledWith('/api/works/{workId}/edit-form', { params: { path: { workId: 3 } } });

    // The refresh answers late; the page must stay on screen meanwhile.
    let finish: (v: unknown) => void = () => undefined;
    get.mockImplementationOnce(() => new Promise((resolve) => { finish = resolve; }));
    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();
    expect(put).toHaveBeenCalledWith('/api/works/{workId}', expect.objectContaining({ params: { path: { workId: 3 } } }));
    expect(page.find('[data-test="loading"]').exists()).toBe(false);
    expect(page.find('[data-test="title"]').exists()).toBe(true);

    finish(answer(200, { ...book, notes: 'Changed elsewhere.' }));
    await flushPromises();

    expect((page.get('[data-test="notes-input"] textarea').element as HTMLTextAreaElement).value).toBe('Typed since');
    expect(page.get('[data-test="notes-state"]').text()).toContain('unsaved');
  });

  it('takes the server notes on a refresh when none are unsaved', async () => {
    const { page, get } = mountPage();
    await flushPromises();
    await page.get('[data-test="edit-work"]').trigger('click');
    await flushPromises();
    get.mockImplementation((path: string) => Promise.resolve(answer(200, path === '/api/books/{bookId}' ? { ...book, notes: 'Changed elsewhere.' } : workForm)));

    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();

    expect((page.get('[data-test="notes-input"] textarea').element as HTMLTextAreaElement).value).toBe('Changed elsewhere.');
  });
});

describe('BookDetailPage back to library', () => {
  // The page sits in a real route, so its leave guard runs on navigation.
  async function mountInRoute(put: ReturnType<typeof vi.fn>) {
    const get = vi.fn((path: string) => Promise.resolve(answer(200, path === '/api/books/{bookId}' ? book : [])));
    const client = { GET: get, PUT: put } as never;
    const router = createRouter({
      history: createMemoryHistory(),
      routes: [
        { path: '/books/:id', name: 'book-detail', component: BookDetailPage, props: (route) => ({ id: route.params.id, client }) },
        { path: '/library', name: 'library', component: { template: '<div data-test="library-page" />' } },
      ],
    });
    await router.push('/books/9');
    const page = mount({ template: '<router-view />' }, { global: { plugins: [createBookcaseVuetify(), router] } });
    await flushPromises();
    return { page, router };
  }

  it('saves dirty notes once, then goes to the library list', async () => {
    const put = vi.fn().mockResolvedValue(answer(204, undefined));
    const { page, router } = await mountInRoute(put);
    await page.get('[data-test="notes-input"] textarea').setValue('Unsaved');

    await page.get('[data-test="library-link"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledTimes(1);
    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Unsaved' } });
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('library'));
  });

  it('stays on the page with the error when the notes cannot be saved', async () => {
    const { page, router } = await mountInRoute(vi.fn().mockResolvedValue(answer(500, {})));
    await page.get('[data-test="notes-input"] textarea').setValue('Unsaved');

    await page.get('[data-test="library-link"]').trigger('click');
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('book-detail');
    expect(page.get('[data-test="edit-error"]').text()).toContain('Could not save the notes');
  });
});
