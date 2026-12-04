import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount, type VueWrapper } from '@vue/test-utils';
import RemoveCopyDialog from './RemoveCopyDialog.vue';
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

function open(post = vi.fn().mockResolvedValue(answer(204, undefined))) {
  const page = mount(RemoveCopyDialog, {
    props: { copyId: 4, copyLabel: 'Copy 1', modelValue: true, client: { POST: post } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, post };
}

// The reason select is driven through its component, as a menu cannot be opened inline.
async function choose(page: ReturnType<typeof mount>, reason: string) {
  (page.getComponent('[data-test="remove-reason"]') as VueWrapper).vm.$emit('update:modelValue', reason);
  await flushPromises();
}

const confirm = (page: ReturnType<typeof mount>) => page.get('[data-test="remove-confirm"]');

describe('RemoveCopyDialog', () => {
  it('names the copy, defaults the date to today and needs a reason', async () => {
    const { page } = open();
    await flushPromises();

    expect(page.text()).toContain('Remove Copy 1');
    expect((page.get('[data-test="remove-date"] input').element as HTMLInputElement).value).toBe(today());
    expect(confirm(page).attributes('disabled')).toBeDefined();

    await choose(page, 'Sold');
    expect(confirm(page).attributes('disabled')).toBeUndefined();
  });

  it('posts the reason, date and trimmed note, then closes and says why', async () => {
    const { page, post } = open();
    await choose(page, 'Lost');
    await page.get('[data-test="remove-date"] input').setValue('2026-03-09');
    await page.get('[data-test="remove-note"] textarea').setValue('  Left on a train ');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/copies/{copyId}/removal', {
      params: { path: { copyId: 4 } },
      body: { reason: 'Lost', removedOn: '2026-03-09', note: 'Left on a train' },
    });
    expect(page.emitted('removed')).toEqual([[4, 'Lost']]);
    expect(page.emitted('update:modelValue')).toEqual([[false]]);
  });

  it('sends a blank note as null', async () => {
    const { page, post } = open();
    await choose(page, 'Donated');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/copies/{copyId}/removal', expect.objectContaining({
      body: { reason: 'Donated', removedOn: today(), note: null },
    }));
  });

  it('stays open and shows the rule the server refused', async () => {
    const post = vi.fn().mockResolvedValue(answer(409, { detail: 'A copy that is lent out cannot be removed.' }));
    const { page } = open(post);
    await choose(page, 'Sold');
    await confirm(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('lent out');
    expect(page.emitted('removed')).toBeUndefined();
    expect(page.emitted('update:modelValue')).toBeUndefined();
  });

  it('refuses a note over the limit until it is shortened', async () => {
    const { page, post } = open();
    await choose(page, 'Sold');
    await page.get('[data-test="remove-note"] textarea').setValue('x'.repeat(501));
    await flushPromises();

    expect(page.get('[data-test="remove-note"]').text()).toContain('At most 500 characters.');
    expect(confirm(page).attributes('disabled')).toBeDefined();
    expect(post).not.toHaveBeenCalled();
  });
});
