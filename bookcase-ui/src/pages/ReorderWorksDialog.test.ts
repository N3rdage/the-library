import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import ReorderWorksDialog from './ReorderWorksDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };
const works = [{ id: 3, title: 'Mort' }, { id: 4, title: 'Sourcery' }, { id: 5, title: 'Eric' }];

function open(put = vi.fn().mockResolvedValue(answer(204, undefined))) {
  const page = mount(ReorderWorksDialog, {
    props: { bookId: 9, works, modelValue: true, client: { PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, put };
}

const titles = (page: ReturnType<typeof mount>) => page.findAll('[data-test="reorder-row"]').map((r) => r.text());

describe('ReorderWorksDialog', () => {
  it('lists the works with labelled move buttons, the ends disabled', async () => {
    const { page } = open();
    await flushPromises();

    expect(titles(page)).toEqual(['Mort', 'Sourcery', 'Eric']);
    expect(page.find('[aria-label="Move Sourcery up"]').exists()).toBe(true);
    expect(page.find('[aria-label="Move Sourcery down"]').exists()).toBe(true);
    expect(page.get('[aria-label="Move Mort up"]').attributes('disabled')).toBeDefined();
    expect(page.get('[aria-label="Move Eric down"]').attributes('disabled')).toBeDefined();
  });

  it('moves a work up and down', async () => {
    const { page } = open();
    await flushPromises();

    await page.get('[aria-label="Move Eric up"]').trigger('click');
    expect(titles(page)).toEqual(['Mort', 'Eric', 'Sourcery']);

    await page.get('[aria-label="Move Mort down"]').trigger('click');
    expect(titles(page)).toEqual(['Eric', 'Mort', 'Sourcery']);
  });

  it('saves the full order, then closes and says so', async () => {
    const { page, put } = open();
    await flushPromises();

    await page.get('[aria-label="Move Eric up"]').trigger('click');
    await page.get('[data-test="reorder-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/books/{bookId}/works/order', {
      params: { path: { bookId: 9 } },
      body: { workIds: [3, 5, 4] },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('closes without saving on Cancel', async () => {
    const { page, put } = open();
    await flushPromises();

    await page.get('[data-test="reorder-cancel"]').trigger('click');

    expect(put).not.toHaveBeenCalled();
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('keeps the dialog open and shows why when the save is refused', async () => {
    const { page } = open(vi.fn().mockResolvedValue(answer(404, { detail: 'That book was not found.' })));
    await flushPromises();

    await page.get('[data-test="reorder-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toBe('That book no longer exists.');
    expect(page.emitted('saved')).toBeUndefined();
  });
});
