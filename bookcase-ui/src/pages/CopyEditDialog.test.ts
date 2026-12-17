import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import CopyEditDialog from './CopyEditDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const form = { id: 4, condition: 'Fine', dateAcquired: '2026-03-09', notes: 'Gift', label: 'Signed' };

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

async function open(opts: {
  copyId?: number;
  formAnswer?: unknown;
  post?: ReturnType<typeof vi.fn>;
  put?: ReturnType<typeof vi.fn>;
} = {}) {
  const get = vi.fn().mockResolvedValue(opts.formAnswer ?? answer(200, form));
  const post = opts.post ?? vi.fn().mockResolvedValue(answer(201, { copyId: 11 }));
  const put = opts.put ?? vi.fn().mockResolvedValue(answer(204, undefined));
  const page = mount(CopyEditDialog, {
    props: { editionId: 5, copyId: opts.copyId, modelValue: true, client: { GET: get, POST: post, PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return { page, get, post, put };
}

const field = (page: ReturnType<typeof mount>, key: string, tag = 'input') =>
  page.get(`[data-test="${key}"] ${tag}`);
const value = (page: ReturnType<typeof mount>, key: string, tag = 'input') =>
  (field(page, key, tag).element as HTMLInputElement).value;

describe('CopyEditDialog add', () => {
  it('does not load a copy and posts the defaults, acquired today, with blanks as null', async () => {
    const now = new Date();
    const today = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
    const { page, get, post } = await open();

    expect(page.text()).toContain('Add copy');
    expect(get).not.toHaveBeenCalled();
    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/editions/{editionId}/copies', {
      params: { path: { editionId: 5 } },
      body: { condition: 'Good', dateAcquired: today, notes: null, label: null },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('sends what was typed, trimmed', async () => {
    const { page, post } = await open();
    await field(page, 'copy-date').setValue('2026-03-09');
    await field(page, 'copy-label').setValue('  Dad\'s ');
    await field(page, 'copy-notes', 'textarea').setValue('Gift');
    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/editions/{editionId}/copies', {
      params: { path: { editionId: 5 } },
      body: { condition: 'Good', dateAcquired: '2026-03-09', notes: 'Gift', label: 'Dad\'s' },
    });
  });

  it('keeps the dialog open and shows the server problem', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'The label must be at most 50 characters.' }));
    const { page } = await open({ post });

    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('The label must be at most 50 characters.');
    expect(page.emitted('saved')).toBeUndefined();
  });

  it('says beside Save what the server refused and moves to that field', async () => {
    const post = vi.fn().mockResolvedValue(answer(400, { errors: { label: ['That label is taken.'] } }));
    const { page } = await open({ post });
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');

    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').attributes('role')).toBe('alert');
    expect(page.get('[data-test="dialog-error"]').text()).toContain('That label is taken.');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Label');
    expect(focus).toHaveBeenCalled();
    focus.mockRestore();
  });

  it('says beside the disabled Save why it is off', async () => {
    const { page } = await open();

    await field(page, 'copy-label').setValue('x'.repeat(51));

    expect(page.get('[data-test="dialog-error"]').text()).toContain('At most 50 characters.');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Label');
  });

  it('refuses a label over the limit until it is shortened', async () => {
    const { page, post } = await open();

    await field(page, 'copy-label').setValue('x'.repeat(51));
    await flushPromises();

    expect(page.get('[data-test="copy-label"]').text()).toContain('At most 50 characters.');
    expect(page.get('[data-test="copy-save"]').attributes('disabled')).toBeDefined();
    expect(post).not.toHaveBeenCalled();

    await field(page, 'copy-label').setValue('x'.repeat(50));
    await flushPromises();
    expect(page.get('[data-test="copy-save"]').attributes('disabled')).toBeUndefined();
  });
});

describe('CopyEditDialog edit', () => {
  it('loads the copy into the fields', async () => {
    const { page, get } = await open({ copyId: 4 });

    expect(get).toHaveBeenCalledWith('/api/copies/{copyId}/edit-form', { params: { path: { copyId: 4 } } });
    expect(page.text()).toContain('Edit copy');
    expect(page.get('[data-test="copy-condition"]').text()).toContain('Fine');
    expect(value(page, 'copy-date')).toBe('2026-03-09');
    expect(value(page, 'copy-label')).toBe('Signed');
    expect(value(page, 'copy-notes', 'textarea')).toBe('Gift');
  });

  it('puts the changes', async () => {
    const { page, put } = await open({ copyId: 4 });
    await field(page, 'copy-label').setValue('');
    await page.get('[data-test="copy-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/copies/{copyId}', {
      params: { path: { copyId: 4 } },
      body: { condition: 'Fine', dateAcquired: '2026-03-09', notes: 'Gift', label: null },
    });
    expect(page.emitted('saved')).toHaveLength(1);
  });

  it('cannot save when the copy did not load', async () => {
    const { page } = await open({ copyId: 4, formAnswer: answer(404, {}) });

    expect(page.get('[data-test="dialog-error"]').text()).toBe('Copy not found.');
    expect(page.find('[data-test="go-to-field"]').exists()).toBe(false);
    expect(page.get('[data-test="copy-save"]').attributes('disabled')).toBeDefined();
  });
});
