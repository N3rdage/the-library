import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import ContentsDialog from './ContentsDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const parsed = {
  lines: [
    { title: 'Mort', author: null },
    { title: 'Eric', author: 'Someone Else' },
    { title: 'Sourcery', author: null },
  ],
};

function open(post = vi.fn((path: string) => Promise.resolve(
  path === '/api/books/contents/parse' ? answer(200, parsed) : answer(200, { added: 2, skipped: 0 })))) {
  const page = mount(ContentsDialog, {
    props: {
      bookId: 9,
      modelValue: true,
      workTitles: ['mort '],
      suggestedAuthor: 'Terry Pratchett',
      client: { POST: post } as never,
    },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, post };
}

const save = (page: ReturnType<typeof mount>) => page.get('[data-test="contents-save"]');

async function readLines(page: ReturnType<typeof mount>) {
  await page.get('[data-test="contents-text"] textarea').setValue('pasted');
  await page.get('[data-test="contents-read"]').trigger('click');
  await flushPromises();
}

describe('ContentsDialog', () => {
  it('prefills the default author and starts with Save disabled at zero', () => {
    const { page } = open();

    expect((page.get('[data-test="contents-default-author"] input').element as HTMLInputElement).value)
      .toBe('Terry Pratchett');
    expect(page.findAll('[data-test="contents-row"]')).toHaveLength(0);
    expect(save(page).text()).toBe('Save 0 works');
    expect(save(page).attributes('disabled')).toBeDefined();
  });

  it('reads the lines through the server into rows, marking the ones already on the book', async () => {
    const { page, post } = open();
    await readLines(page);

    expect(post).toHaveBeenCalledWith('/api/books/contents/parse', { body: { text: 'pasted' } });
    expect(page.findAll('[data-test="contents-row"]')).toHaveLength(3);
    expect(page.findAll('[data-test="contents-on-book"]')).toHaveLength(1);
    expect(page.findAll('[data-test="contents-row"]')[0]!.text()).toContain('already on this book');
    expect(save(page).text()).toBe('Save 2 works');
    expect(page.findAll('[data-test="contents-author"] input')[0]!.attributes('placeholder')).toBe('Terry Pratchett');
  });

  it('removes a line', async () => {
    const { page } = open();
    await readLines(page);

    await page.findAll('[aria-label="Remove line"]')[1]!.trigger('click');

    expect(page.findAll('[data-test="contents-row"]')).toHaveLength(2);
    expect(save(page).text()).toBe('Save 1 work');
  });

  it('saves the non-blank rows with the default author, closes and reports the counts', async () => {
    const { page, post } = open();
    await readLines(page);

    await save(page).trigger('click');
    await flushPromises();

    expect(post).toHaveBeenCalledWith('/api/books/{bookId}/works/contents', {
      params: { path: { bookId: 9 } },
      body: {
        defaultAuthor: 'Terry Pratchett',
        lines: [
          { title: 'Mort', author: null },
          { title: 'Eric', author: 'Someone Else' },
          { title: 'Sourcery', author: null },
        ],
      },
    });
    expect(page.emitted('saved')).toEqual([[{ added: 2, skipped: 0 }]]);
    expect(page.find('[data-test="contents-dialog"]').exists()).toBe(false);
  });

  it('shows a server refusal in the dialog and stays open', async () => {
    const post = vi.fn((path: string) => Promise.resolve(path === '/api/books/contents/parse'
      ? answer(200, parsed)
      : answer(400, { title: 'Bad', status: 400, errors: { 'lines[2].author': ['Add an author to this line.'] } })));
    const { page } = open(post);
    await readLines(page);

    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('Add an author to this line.');
    expect(page.emitted('saved')).toBeUndefined();
    expect(page.find('[data-test="contents-dialog"]').exists()).toBe(true);
  });
});
