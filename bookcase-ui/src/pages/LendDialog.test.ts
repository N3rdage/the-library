import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import LendDialog from './LendDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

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
  (page.getComponent('[data-test="lend-borrower"]') as VueWrapper).vm.$emit('update:search', name);
  (page.getComponent('[data-test="lend-borrower"]') as VueWrapper).vm.$emit('update:modelValue', name);
  await flushPromises();
}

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

  it('suggests borrowers for what is typed', async () => {
    vi.useFakeTimers();
    try {
      const { page, get } = open();
      await typeName(page, 'An');
      await vi.advanceTimersByTimeAsync(300);
      await flushPromises();

      expect(get).toHaveBeenCalledWith('/api/loans/borrowers', { params: { query: { prefix: 'An' } } });
      expect(((page.getComponent('[data-test="lend-borrower"]') as VueWrapper).vm.$props as { items: string[] }).items).toEqual(['Ann', 'Andy']);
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
});
