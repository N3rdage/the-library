import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { createMemoryHistory, createRouter, RouterView } from 'vue-router';
import { h } from 'vue';
import BookDetailPage from './BookDetailPage.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);
afterEach(() => vi.useRealTimers());

type Mock = ReturnType<typeof vi.fn>;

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
  works: [],
  editions: [],
  tags: [],
  series: null,
  synopsis: null,
};

// A dialog that renders in place, so its content can be found in the page.
const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

async function mountRouted(others: { get?: Mock; put?: Mock; del?: Mock }) {
  const client = { GET: others.get ?? vi.fn().mockResolvedValue(answer(200, book)), PUT: others.put, DELETE: others.del } as never;
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { render: () => h('div', { 'data-test': 'home' }) } },
      { path: '/books/:id', name: 'book-detail', component: BookDetailPage, props: (r) => ({ id: r.params.id, client }) },
      { path: '/library', name: 'library', component: { render: () => h('div', { 'data-test': 'library' }) } },
      { path: '/elsewhere', name: 'elsewhere', component: { render: () => h('div', { 'data-test': 'elsewhere' }) } },
    ],
  });
  await router.push('/books/9');
  const page = mount({ render: () => h(RouterView) }, {
    global: { plugins: [router, createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return { page, router };
}

describe('BookDetailPage delete', () => {
  it('names the book in the confirm, deletes, and goes to the home route', async () => {
    const del = vi.fn().mockResolvedValue(answer(204, undefined));
    const { page, router } = await mountRouted({ del });

    expect(page.find('[data-test="delete-dialog"]').exists()).toBe(false);
    await page.get('[data-test="delete-book"]').trigger('click');
    expect(page.get('[data-test="delete-dialog"]').text()).toContain('"Mort"');
    expect(del).not.toHaveBeenCalled();

    await page.get('[data-test="delete-confirm"]').trigger('click');
    await flushPromises();

    expect(del).toHaveBeenCalledWith('/api/books/{bookId}', { params: { path: { bookId: 9 } } });
    await vi.waitFor(() => expect(router.currentRoute.value.name).toBe('home'));
  });

  it('does nothing when the confirm is cancelled', async () => {
    const del = vi.fn();
    const { page, router } = await mountRouted({ del });

    await page.get('[data-test="delete-book"]').trigger('click');
    await page.get('[data-test="delete-cancel"]').trigger('click');

    expect(del).not.toHaveBeenCalled();
    expect(page.find('[data-test="delete-dialog"]').exists()).toBe(false);
    expect(router.currentRoute.value.name).toBe('book-detail');
  });

  it('shows the refusal and stays when a copy is lent out', async () => {
    const del = vi.fn().mockResolvedValue(answer(409, { detail: 'A copy is lent out.' }));
    const { page, router } = await mountRouted({ del });

    await page.get('[data-test="delete-book"]').trigger('click');
    await page.get('[data-test="delete-confirm"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="delete-error"]').text()).toContain('A copy is lent out.');
    expect(router.currentRoute.value.name).toBe('book-detail');
  });

  it('does not try to save dirty notes of a book it just deleted', async () => {
    vi.useFakeTimers();
    const put = vi.fn().mockResolvedValue(answer(204, undefined));
    const del = vi.fn().mockResolvedValue(answer(204, undefined));
    const { page, router } = await mountRouted({ put, del });

    await page.get('[data-test="notes-input"] textarea').setValue('typed');
    await page.get('[data-test="delete-book"]').trigger('click');
    await page.get('[data-test="delete-confirm"]').trigger('click');
    await flushPromises();
    await vi.advanceTimersByTimeAsync(2000);

    expect(router.currentRoute.value.name).toBe('home');
    expect(put).not.toHaveBeenCalled();
  });
});

describe('BookDetailPage leaving', () => {
  it('saves dirty notes before leaving, then leaves', async () => {
    const put = vi.fn().mockResolvedValue(answer(204, undefined));
    const { page, router } = await mountRouted({ put });

    await page.get('[data-test="notes-input"] textarea').setValue('Unsaved');
    await router.push('/elsewhere');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/notes', { params: { path: { bookId: 9 } }, body: { notes: 'Unsaved' } });
    expect(router.currentRoute.value.name).toBe('elsewhere');
  });

  it('stays on the page and shows the error when the notes cannot be saved', async () => {
    const put = vi.fn().mockResolvedValue(answer(500, {}));
    const { page, router } = await mountRouted({ put });

    await page.get('[data-test="notes-input"] textarea').setValue('Unsaved');
    await router.push('/elsewhere');
    await flushPromises();

    expect(router.currentRoute.value.name).toBe('book-detail');
    expect(page.get('[data-test="edit-error"]').text()).toContain('Could not save the notes');
    expect((page.get('[data-test="notes-input"] textarea').element as HTMLTextAreaElement).value).toBe('Unsaved');
  });
});

describe('BookDetailPage rating races', () => {
  it('keeps the newer rating when an older save fails after it', async () => {
    let failFirst: (v: unknown) => void = () => undefined;
    const put = vi.fn()
      .mockReturnValueOnce(new Promise((resolve) => { failFirst = resolve; }))
      .mockResolvedValueOnce(answer(204, undefined));
    const { page } = await mountRouted({ put });
    const rating = () => page.getComponent('[data-test="rating"]') as unknown as { vm: { $emit: (e: string, v: number) => void }; props: (k: string) => unknown };

    rating().vm.$emit('update:modelValue', 1);
    rating().vm.$emit('update:modelValue', 5);
    await flushPromises();
    failFirst(answer(500, {}));
    await flushPromises();

    expect(rating().props('modelValue')).toBe(5);
  });
});
