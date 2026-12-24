import { afterEach, describe, expect, it, vi } from 'vitest';
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import ContentsDialog from './ContentsDialog.vue';
import { createBookcaseVuetify } from '../theme/vuetify';

vi.mock('../photos/resizeJpeg', () => ({ resizeToJpeg: vi.fn((file: Blob) => Promise.resolve(file)) }));

enableAutoUnmount(afterEach);

function answer(status: number, body: unknown) {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

const InlineDialog = { props: ['modelValue'], template: '<div v-if="modelValue"><slot /></div>' };

const reading = {
  looksLikeChapters: false,
  lines: [
    { title: 'The Lamp Maker', author: 'Ada Quill', unreadable: false, status: 'OnBook', matchedWorkId: 1, matchedWorkTitle: 'The Lamp Maker', matchedWorkAuthor: 'Ada Quill' },
    { title: 'Salt Roads', author: null, unreadable: false, status: 'New', matchedWorkId: null, matchedWorkTitle: null, matchedWorkAuthor: null },
    { title: 'Tide Song', author: 'Bo Marrow', unreadable: false, status: 'New', matchedWorkId: null, matchedWorkTitle: null, matchedWorkAuthor: null },
    { title: 'Glass Harbour', author: 'Cy Fenn', unreadable: false, status: 'ExistingWork', matchedWorkId: 42, matchedWorkTitle: 'Glass Harbor', matchedWorkAuthor: 'Cy Fenn' },
    { title: 'Smudged line', author: null, unreadable: true, status: 'New', matchedWorkId: null, matchedWorkTitle: null, matchedWorkAuthor: null },
  ],
  notOnPage: [{ id: 7, title: 'Hidden Orchard', author: 'Di Lorne' }],
};

function open(read: () => unknown = () => answer(200, reading)) {
  const post = vi.fn((path: string) => Promise.resolve(
    path === '/api/books/{bookId}/contents/photos' ? read() : answer(200, { added: 2 })));
  const page = mount(ContentsDialog, {
    props: {
      bookId: 9,
      modelValue: true,
      workTitles: [],
      suggestedAuthor: 'Default Person',
      client: { POST: post } as never,
    },
    global: { plugins: [createBookcaseVuetify()], stubs: { VDialog: InlineDialog } },
  });
  return { page, post };
}

type Page = ReturnType<typeof mount>;
const save = (page: Page) => page.get('[data-test="contents-save"]');

async function readPhotos(page: Page, count = 2) {
  await page.get('[data-test="contents-mode-photos"]').trigger('click');
  const field = page.get('[data-test="contents-photo-gallery"]');
  const files = Array.from({ length: count }, (_, i) => new File(['jpeg'], `page-${i}.jpg`));
  Object.defineProperty(field.element, 'files', { value: files, configurable: true });
  await field.trigger('change');
  await flushPromises();
  await page.get('[data-test="contents-photos-read"]').trigger('click');
  await flushPromises();
}

const inputValues = (page: Page, test: string) =>
  page.findAll(`[data-test="${test}"] input`).map((i) => (i.element as HTMLInputElement).value);

describe('ContentsDialog from photos', () => {
  it('sends the photos as multipart and groups the reading', async () => {
    const { page, post } = open();
    await readPhotos(page);

    const [path, init] = post.mock.calls[0] as unknown as [string, { params: unknown; bodySerializer: () => FormData }];
    expect(path).toBe('/api/books/{bookId}/contents/photos');
    expect(init.params).toEqual({ path: { bookId: 9 } });
    expect(init.bodySerializer().getAll('photos')).toHaveLength(2);
    expect(page.get('[data-test="contents-photo-count"]').text()).toBe('2 of 4 photos');
    expect(page.get('[data-test="contents-recorded"]').text()).toContain('The Lamp Maker by Ada Quill');
    expect(page.findAll('[data-test="contents-new-row"]')).toHaveLength(4);
    expect(page.get('[data-test="contents-existing"]').text())
      .toContain('attaches your existing work Glass Harbor by Cy Fenn');
    expect(page.get('[data-test="contents-not-on-page"]').text()).toContain('Hidden Orchard by Di Lorne');
    expect(page.findAll('[data-test="contents-unreadable"]')).toHaveLength(1);
  });

  it('keeps no more than four photos and lets one be removed', async () => {
    const { page } = open();
    await readPhotos(page, 6);
    expect(page.get('[data-test="contents-photo-count"]').text()).toBe('4 of 4 photos');

    await page.findAll('[data-test="contents-photo-remove"]')[0]!.trigger('click');

    expect(page.get('[data-test="contents-photo-count"]').text()).toBe('3 of 4 photos');
  });

  it('proposes nothing when the page looks like chapters', async () => {
    const { page } = open(() => answer(200, { ...reading, looksLikeChapters: true }));
    await readPhotos(page);

    expect(page.get('[data-test="contents-chapters"]').text()).toContain('list of chapters');
    expect(page.find('[data-test="contents-new"]').exists()).toBe(false);
    expect(save(page).text()).toBe('Save 0 works');
    expect(save(page).attributes('disabled')).toBeDefined();
  });

  it('leaves a missing author blank and blocks saving until it is filled', async () => {
    const { page } = open();
    await readPhotos(page);

    expect(inputValues(page, 'contents-new-author')).toEqual(['', 'Bo Marrow', '']);
    expect(save(page).text()).toBe('Save 3 works');
    expect(save(page).attributes('disabled')).toBeDefined();
    expect(page.find('[data-test="contents-needs-author"]').exists()).toBe(true);

    await page.findAll('[data-test="contents-new-tick"] input')[0]!.setValue(false);

    expect(save(page).text()).toBe('Save 2 works');
    expect(save(page).attributes('disabled')).toBeUndefined();
  });

  it('saves only the ticked lines in one batch request', async () => {
    const { page, post } = open();
    await readPhotos(page);
    await page.findAll('[data-test="contents-new-author"] input')[0]!.setValue('Eve Hallow');
    await page.findAll('[data-test="contents-new-tick"] input')[1]!.setValue(false);

    await save(page).trigger('click');
    await flushPromises();

    const batches = (post.mock.calls as unknown[][]).filter((c) => c[0] === '/api/books/{bookId}/works/batch');
    expect(batches).toHaveLength(1);
    const none = { subtitle: null, firstPublished: null, contributors: null, genreIds: null };
    expect(batches[0]![1]).toEqual({
      params: { path: { bookId: 9 } },
      body: {
        rows: [
          { ...none, attachedWorkId: null, title: 'Salt Roads', authors: ['Eve Hallow'] },
          { ...none, attachedWorkId: 42, title: null, authors: null },
        ],
        singleAuthor: false,
        singleGenre: false,
        sharedAuthors: null,
        sharedGenreIds: null,
      },
    });
    expect(page.emitted('saved')).toEqual([[{ added: 2, skipped: 0 }]]);
    expect(page.find('[data-test="contents-dialog"]').exists()).toBe(false);
  });

  it('shows why the photos could not be read', async () => {
    const { page } = open(() => answer(422, { title: 'Unreadable', status: 422, detail: 'No contents page was found.' }));
    await readPhotos(page);

    expect(page.get('[data-test="contents-photos-error"]').text()).toContain('No contents page was found.');
    expect(page.find('[data-test="contents-new"]').exists()).toBe(false);
  });

  it('shows why a save failed and stays open', async () => {
    const { page, post } = open();
    post.mockImplementation((path: string) => Promise.resolve(path === '/api/books/{bookId}/contents/photos'
      ? answer(200, reading)
      : answer(400, { title: 'Invalid', status: 400, detail: 'A work needs a title.' })));
    await readPhotos(page);
    await page.findAll('[data-test="contents-new-tick"] input')[0]!.setValue(false);

    await save(page).trigger('click');
    await flushPromises();

    expect(page.get('[data-test="dialog-error"]').text()).toContain('A work needs a title.');
    expect(page.emitted('saved')).toBeUndefined();
    expect(page.find('[data-test="contents-dialog"]').exists()).toBe(true);
    expect(page.findAll('[data-test="contents-new-row"]')).toHaveLength(4);
  });

  it('clears the earlier lines when a second read fails', async () => {
    let calls = 0;
    const { page } = open(() => (++calls === 1
      ? answer(200, reading)
      : answer(422, { title: 'Unreadable', status: 422, detail: 'No contents page was found.' })));
    await readPhotos(page);
    expect(page.findAll('[data-test="contents-new-row"]')).toHaveLength(4);

    await page.get('[data-test="contents-photos-read"]').trigger('click');
    await flushPromises();

    expect(page.get('[data-test="contents-photos-error"]').text()).toContain('No contents page was found.');
    expect(page.find('[data-test="contents-new"]').exists()).toBe(false);
    expect(page.find('[data-test="contents-recorded"]').exists()).toBe(false);
    expect(page.find('[data-test="contents-not-on-page"]').exists()).toBe(false);
    expect(save(page).text()).toBe('Save 0 works');
    expect(save(page).attributes('disabled')).toBeDefined();
  });

  it('shows a connection message when reading throws', async () => {
    const { page } = open(() => { throw new Error('offline'); });
    await readPhotos(page);

    expect(page.get('[data-test="contents-photos-error"]').text()).toContain('Check your connection');
  });
});
