import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { flushPromises, mount } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import AddBookPage from './AddBookPage.vue';
import { emptyForm, type AddBookForm } from './addBookRules';
import { draftDatabaseName, loadDraft, saveDraft } from '../drafts/draftStore';
import { createBookcaseVuetify } from '../theme/vuetify';

const key = 'add-book';

// IndexedDB answers on later timers than a microtask flush waits for.
async function settle() {
  await new Promise((resolve) => setTimeout(resolve, 50));
  await flushPromises();
}

type Answer = { data?: unknown; error?: unknown; response: Response };

function answer(status: number, body: unknown): Answer {
  const response = new Response(null, { status });
  return status < 400 ? { data: body, response } : { error: body, response };
}

function fakeClient(post: ReturnType<typeof vi.fn>, get = vi.fn()) {
  return { POST: post, GET: get } as never;
}

function mountPage(client: never) {
  return mount(AddBookPage, { props: { client }, global: { plugins: [createBookcaseVuetify()] } });
}

async function mountWithDraft(client: never, changes: Partial<AddBookForm> = {}) {
  await saveDraft(key, { ...emptyForm(), title: 'Dune', author: 'Frank Herbert', isbn: '9780441172719', ...changes });
  const page = mountPage(client);
  await settle();
  return page;
}

async function save(page: ReturnType<typeof mountPage>) {
  await page.get('form').trigger('submit');
  await settle();
}

const existingMatch = {
  bookId: 7,
  editionId: 12,
  title: 'Dune',
  authors: 'Frank Herbert',
  copyCount: 1,
  format: 'TradePaperback',
};

afterEach(async () => {
  await deleteDB(draftDatabaseName);
});

describe('AddBookPage', () => {
  it('restores the draft with its time and fills the form', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()));

    expect(page.get('[data-test="draft-restored"]').text()).toMatch(/^Draft from .+ restored/);
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Dune');
  });

  it('keeps the stored time when it only restores', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const before = (await loadDraft(key))?.savedAt;
    mountPage(fakeClient(vi.fn()));
    await settle();

    expect((await loadDraft(key))?.savedAt).toBe(before);
  });

  it('discards the draft and resets the form', async () => {
    const page = await mountWithDraft(fakeClient(vi.fn()));

    await page.get('[data-test="discard-draft"]').trigger('click');
    await settle();

    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('');
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('saves a draft on every change', async () => {
    const page = mountPage(fakeClient(vi.fn()));
    await settle();

    await page.get('[data-test="title"] input').setValue('Emma');
    await settle();

    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma');
  });

  it('sends the mapped request, then clears the draft and shows the wishlist message', async () => {
    const post = vi.fn().mockResolvedValue(answer(201, { bookId: 7, wishlistMessage: 'Removed from the wishlist.' }));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(post).toHaveBeenCalledWith('/api/books', {
      body: expect.objectContaining({ title: 'Dune', work: expect.objectContaining({ synopsisSource: 'None' }) }),
    });
    expect(page.get('[data-test="notice"]').text()).toContain('Removed from the wishlist.');
    expect(await loadDraft(key)).toBeUndefined();
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
  });

  it('does not call the server while the form breaks a rule', async () => {
    const post = vi.fn();
    const page = await mountWithDraft(fakeClient(post), { author: '' });

    await save(page);

    expect(post).not.toHaveBeenCalled();
    expect(page.get('[data-test="author"]').text()).toContain('Enter an author.');
  });

  it('says there is no signal and keeps the draft when the request fails', async () => {
    const post = vi.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    const page = await mountWithDraft(fakeClient(post));

    await save(page);

    expect(page.get('[data-test="notice"]').text()).toContain('no signal');
    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Dune');
  });

  it('shows a 400 problem against its fields and keeps the draft', async () => {
    const post = vi
      .fn()
      .mockResolvedValue(answer(400, { errors: { 'edition.datePrinted': ['Could not read that date.'], body: ['Odd.'] } }));
    const page = await mountWithDraft(fakeClient(post), { datePrinted: 'someday' });

    await save(page);

    expect(page.get('[data-test="datePrinted"]').text()).toContain('Could not read that date.');
    expect(page.get('[data-test="general-error"]').text()).toBe('Odd.');
    expect(await loadDraft(key)).toBeDefined();
  });

  it('makes one request when the form is submitted twice while the first is pending', async () => {
    let finish: (value: Answer) => void = () => undefined;
    const post = vi.fn().mockReturnValue(new Promise<Answer>((resolve) => (finish = resolve)));
    const page = await mountWithDraft(fakeClient(post));

    await page.get('form').trigger('submit');
    await page.get('form').trigger('submit');
    finish(answer(201, { bookId: 7 }));
    await settle();

    expect(post).toHaveBeenCalledTimes(1);
  });

  it('keeps what was typed before the stored draft finished loading', async () => {
    await saveDraft(key, { ...emptyForm(), title: 'Dune' });
    const page = mountPage(fakeClient(vi.fn()));
    await page.get('[data-test="title"] input').setValue('Emma');
    await settle();

    expect((page.get('[data-test="title"] input').element as HTMLInputElement).value).toBe('Emma');
    expect(page.find('[data-test="draft-restored"]').exists()).toBe(false);
    expect((await loadDraft<AddBookForm>(key))?.value.title).toBe('Emma');
  });

  it('shows the existing book on a 409 and adds another copy to it', async () => {
    const taken = '“Dune” with ISBN 9780441172719 is already in the library.';
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: taken }))
      .mockResolvedValueOnce(answer(201, { copyId: 3 }));
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null }));
    const page = await mountWithDraft(fakeClient(post, get), { copyCondition: 'Fine' });

    await save(page);

    expect(get).toHaveBeenCalledWith('/api/lookups/isbn/{isbn}', { params: { path: { isbn: '9780441172719' } } });
    expect(page.get('[data-test="notice"]').text()).toContain(taken);
    expect(page.get('[data-test="existing"]').text()).toContain('Dune by Frank Herbert');

    await page.get('[data-test="add-copy"]').trigger('click');
    await settle();

    expect(post).toHaveBeenLastCalledWith('/api/editions/{editionId}/copies', {
      params: { path: { editionId: 12 } },
      body: { condition: 'Fine', dateAcquired: null, notes: null, label: null },
    });
    expect(page.get('[data-test="notice"]').text()).toBe('Added another copy of Dune.');
    expect(page.find('[data-test="existing"]').exists()).toBe(false);
    expect(await loadDraft(key)).toBeUndefined();
  });

  it('keeps the draft when adding the copy fails', async () => {
    const post = vi
      .fn()
      .mockResolvedValueOnce(answer(409, { title: 'Conflict', status: 409, detail: 'Already in the library.' }))
      .mockRejectedValueOnce(new TypeError('Failed to fetch'));
    const get = vi.fn().mockResolvedValue(answer(200, { existing: existingMatch, match: null, seriesSuggestion: null }));
    const page = await mountWithDraft(fakeClient(post, get));
    await save(page);

    await page.get('[data-test="add-copy"]').trigger('click');
    await settle();

    expect(page.get('[data-test="notice"]').text()).toContain('no signal');
    expect(await loadDraft(key)).toBeDefined();
  });
});
