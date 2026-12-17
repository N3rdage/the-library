import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import WorkEditDialog from './WorkEditDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const form = {
  id: 3,
  title: 'Mort',
  subtitle: 'A tale',
  authors: ['Terry Pratchett'],
  contributors: [{ name: 'Paul Kidby', role: 'Illustrator' }],
  firstPublished: 'Oct 1973',
  genreIds: [2],
  synopsis: 'Words.',
};

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

async function open(put = vi.fn().mockResolvedValue(answer(204, undefined))) {
  const get = vi.fn((path: string) => Promise.resolve(
    path === '/api/genres/options' ? answer(200, [{ id: 2, name: 'Fantasy', parentId: null }]) : answer(200, form)));
  const page = mount(WorkEditDialog, {
    props: { workId: 3, modelValue: true, client: { GET: get, PUT: put } as never },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  await flushPromises();
  return { page, put, get };
}

const input = (page: ReturnType<typeof mount>, key: string) => page.get(`[data-test="${key}"] input`);

describe('WorkEditDialog', () => {
  it('shows the synopsis hint and counter', async () => {
    const { page } = await open();
    const synopsis = page.get('[data-test="work-synopsis-input"]');

    expect(synopsis.text()).toContain('What the work is about. Leave blank for none.');
    expect(synopsis.text()).toContain('6 / 4000');
    expect(synopsis.get('textarea').attributes('maxlength')).toBe('4000');
  });

  it('loads the form and sends the edit as the server expects it', async () => {
    const { page, put, get } = await open();

    expect(get).toHaveBeenCalledWith('/api/works/{workId}/edit-form', { params: { path: { workId: 3 } } });
    expect((input(page, 'work-title').element as HTMLInputElement).value).toBe('Mort');
    expect((input(page, 'work-first-published').element as HTMLInputElement).value).toBe('Oct 1973');
    expect(page.get('[data-test="work-contributor"]').text()).toContain('Paul Kidby (Illustrator)');

    await input(page, 'work-title').setValue('Mort II');
    await input(page, 'contributor-name').setValue('Jo Editor');
    await page.get('[data-test="contributor-add"]').trigger('click');
    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();

    expect(put).toHaveBeenCalledWith('/api/works/{workId}', {
      params: { path: { workId: 3 } },
      body: {
        title: 'Mort II',
        subtitle: 'A tale',
        authors: ['Terry Pratchett'],
        contributors: [{ name: 'Paul Kidby', role: 'Illustrator' }, { name: 'Jo Editor', role: 'Editor' }],
        firstPublished: 'Oct 1973',
        genreIds: [2],
        synopsis: 'Words.',
      },
    });
    expect(page.emitted('saved')).toHaveLength(1);
    expect(page.emitted('update:modelValue')?.[0]).toEqual([false]);
  });

  it('suggests up to ten existing authors for what is typed and still takes a new name', async () => {
    vi.useFakeTimers();
    try {
      const names = Array.from({ length: 12 }, (_, i) => `Terry ${i}`);
      const { page, put, get } = await open();
      get.mockImplementation((path: string) => Promise.resolve(
        path === '/api/authors' ? answer(200, [...names, 'Terry Pratchett', 'Iain Banks'].map((name) => ({ name }))) : answer(200, form)));
      const box = page.get('[data-test="work-authors"]').getComponent({ name: 'VCombobox' });

      box.vm.$emit('update:search', 'terry');
      await vi.advanceTimersByTimeAsync(300);
      await flushPromises();

      expect((box.vm.$props as { items: string[] }).items).toEqual(names.slice(0, 10));
      expect(get).toHaveBeenCalledWith('/api/authors');
      expect(page.get('[data-test="work-authors"]').text()).toContain('Type to find existing or create new');

      box.vm.$emit('update:modelValue', ['Terry Pratchett', 'Brand New']);
      await flushPromises();
      await page.get('[data-test="work-save"]').trigger('click');
      await flushPromises();

      expect(put).toHaveBeenCalledWith('/api/works/{workId}', expect.objectContaining({
        body: expect.objectContaining({ authors: ['Terry Pratchett', 'Brand New'] }),
      }));
    } finally {
      vi.useRealTimers();
    }
  });

  it('disables Save for a blank title', async () => {
    const { page } = await open();
    const save = () => page.get('[data-test="work-save"]').attributes('disabled');

    expect(save()).toBeUndefined();
    await input(page, 'work-title').setValue('  ');
    expect(save()).toBeDefined();
  });

  it('shows a refusal and stays open', async () => {
    const { page } = await open(vi.fn().mockResolvedValue(answer(409, { detail: 'A work needs at least one contributor.' })));

    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('at least one contributor');
    expect(page.emitted('saved')).toBeUndefined();
    expect(page.emitted('update:modelValue')).toBeUndefined();
  });

  it('shows the first validation message of a 400', async () => {
    const { page } = await open(vi.fn().mockResolvedValue(answer(400, { errors: { firstPublished: ['Couldn\'t read that date.'] } })));

    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('read that date');
  });

  it('says beside Save what the server refused and moves to that field', async () => {
    const { page } = await open(vi.fn().mockResolvedValue(answer(400, { errors: { firstPublished: ['Couldn\'t read that date.'] } })));
    const focus = vi.spyOn(HTMLElement.prototype, 'focus');

    await page.get('[data-test="work-save"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').attributes('role')).toBe('alert');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to First published');
    expect(focus).toHaveBeenCalled();
    focus.mockRestore();
  });

  it('says beside the disabled Save why it is off', async () => {
    const { page } = await open();

    await input(page, 'work-title').setValue('  ');

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Title is required.');
    expect(page.get('[data-test="go-to-field"]').text()).toBe('Go to Title');
  });

  it('blames no field while the work is loading', async () => {
    const get = vi.fn(() => new Promise(() => {}));
    const page = mount(WorkEditDialog, {
      props: { workId: 3, modelValue: true, client: { GET: get, PUT: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.find('[data-test="dialog-error"]').exists()).toBe(false);
  });

  it('shows only the load error when the work is gone', async () => {
    const get = vi.fn((path: string) => Promise.resolve(path === '/api/genres/options' ? answer(200, []) : answer(404, {})));
    const page = mount(WorkEditDialog, {
      props: { workId: 3, modelValue: true, client: { GET: get, PUT: vi.fn() } as never },
      global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
    });
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toBe('Work not found.');
    expect(page.find('[data-test="go-to-field"]').exists()).toBe(false);
  });
});
