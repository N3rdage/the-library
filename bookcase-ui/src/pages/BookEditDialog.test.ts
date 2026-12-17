import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import BookEditDialog from './BookEditDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const form = { id: 9, title: 'Mort', category: 'Fiction', coverUrl: 'http://127.0.0.1:10000/mort.jpg', seriesId: 4, seriesOrder: '4', synopsis: 'Words.' };
const series = [{ id: 4, name: 'Discworld', type: 'Series' }, { id: 5, name: 'Dune', type: 'Series' }];

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

async function open(put = vi.fn().mockResolvedValue(answer(204, undefined)), loaded = form) {
  const get = vi.fn((path: string) => Promise.resolve(path === '/api/series/options' ? answer(200, series) : answer(200, loaded)));
  const page = mount(BookEditDialog, {
    props: { bookId: 9, modelValue: true, client: { GET: get, PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return { page, put, get };
}

const input = (page: ReturnType<typeof mount>, key: string) => page.get(`[data-test="${key}"] input`);

describe('BookEditDialog', () => {
  it('loads the form and sends the edit as the server expects it', async () => {
    const { page, put, get } = await open();

    expect(get).toHaveBeenCalledWith('/api/books/{bookId}/edit-form', { params: { path: { bookId: 9 } } });
    expect((input(page, 'edit-title').element as HTMLInputElement).value).toBe('Mort');
    expect((input(page, 'edit-order').element as HTMLInputElement).value).toBe('4');

    await input(page, 'edit-title').setValue('Mort II');
    await page.get('[data-test="edit-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}', {
      params: { path: { bookId: 9 } },
      body: { title: 'Mort II', category: 'Fiction', coverUrl: 'http://127.0.0.1:10000/mort.jpg', seriesId: 4, seriesOrder: '4', synopsis: 'Words.' },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')?.[0]).toEqual([false]);
  });

  it('shows the helper text and a synopsis counter', async () => {
    const { page } = await open();
    const text = (key: string) => page.get(`[data-test="${key}"]`).text();

    expect(text('edit-cover')).toContain('Optional. Shown on the Library list and the Book detail header.');
    expect(text('edit-order')).toContain("Whole number, or '4.5' for an interquel.");
    expect(text('edit-synopsis')).toContain("The book as a whole, such as a collection's blurb. Leave blank for none.");
    expect(text('edit-synopsis')).toContain('6 / 4000');
    expect(page.get('[data-test="edit-synopsis"] textarea').attributes('maxlength')).toBe('4000');
  });

  it('disables Save for a blank title and for an edited cover URL that is not https', async () => {
    const { page } = await open();
    const save = () => page.get('[data-test="edit-save"]').attributes('disabled');

    expect(save()).toBeUndefined();
    await input(page, 'edit-title').setValue('  ');
    expect(save()).toBeDefined();
    await input(page, 'edit-title').setValue('Mort');
    await input(page, 'edit-cover').setValue('ftp://x/y.jpg');
    expect(save()).toBeDefined();
    await input(page, 'edit-cover').setValue('https://covers.example/y.jpg');
    expect(save()).toBeUndefined();
  });

  it('resets the order when the series changes, not when the same one is picked again', async () => {
    const { page } = await open();
    const select = page.getComponent('[data-test="edit-series"]') as unknown as { vm: { $emit: (e: string, v: number | null) => void } };

    select.vm.$emit('update:modelValue', 4);
    await flushPromises();
    expect((input(page, 'edit-order').element as HTMLInputElement).value).toBe('4');

    select.vm.$emit('update:modelValue', 5);
    await flushPromises();
    expect((input(page, 'edit-order').element as HTMLInputElement).value).toBe('');
  });

  it('clears the series with None and hides the order', async () => {
    const { page, put } = await open();
    const select = page.getComponent('[data-test="edit-series"]') as unknown as { vm: { $emit: (e: string, v: number | null) => void } };

    select.vm.$emit('update:modelValue', null);
    await flushPromises();
    expect(page.find('[data-test="edit-order"]').exists()).toBe(false);

    await page.get('[data-test="edit-save"]').trigger('click');
    await flushPromises();
    expect(put.mock.calls[0]?.[1].body).toMatchObject({ seriesId: null, seriesOrder: null });
  });

  it('shows the server error in the dialog and stays open', async () => {
    const { page } = await open(vi.fn().mockResolvedValue(answer(400, { errors: { coverUrl: ['Cover URL must be https.'] } })));

    await page.get('[data-test="edit-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Cover URL must be https.');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('says beside Save what the server refused and moves to that field', async () => {
    const { page } = await open(vi.fn().mockResolvedValue(answer(400, { errors: { coverUrl: ['Cover URL must be https.'] } })));
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');

    await page.get('[data-test="edit-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').attributes('role')).toBe('alert');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Cover image URL');
    expect(focus).toHaveBeenCalled();
    focus.mockRestore();
  });

  it('says beside the disabled Save why it is off', async () => {
    const { page } = await open();

    await input(page, 'edit-title').setValue('  ');

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Title is required.');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Title');
  });

  it('blames no field while the book is loading', async () => {
    const get = vi.fn(() => new Promise(() => {}));
    const page = mount(BookEditDialog, {
      props: { bookId: 9, modelValue: true, client: { GET: get, PUT: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.find('[data-test="dialog-error"]').exists()).toBe(false);
  });

  it('shows only the load error when the book is gone', async () => {
    const get = vi.fn((path: string) => Promise.resolve(path === '/api/series/options' ? answer(200, series) : answer(404, {})));
    const page = mount(BookEditDialog, {
      props: { bookId: 9, modelValue: true, client: { GET: get, PUT: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toBe('That book no longer exists.');
    expect(page.find('[data-test="go-to-field"]').exists()).toBe(false);
  });
});
