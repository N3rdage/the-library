import 'fake-indexeddb/auto';
import { deleteDB } from 'idb';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { clearDraft, draftDatabaseName, loadDraft, saveDraft } from './draftStore';

afterEach(async () => {
  vi.unstubAllGlobals();
  await deleteDB(draftDatabaseName);
});

describe('draftStore', () => {
  it('loads what was saved', async () => {
    await saveDraft('add-book', { title: 'Dune', copies: 2 });

    expect((await loadDraft<{ title: string; copies: number }>('add-book'))?.value).toEqual({ title: 'Dune', copies: 2 });
  });

  it('loads the time it was saved', async () => {
    const before = Date.now();
    await saveDraft('add-book', 'a');

    const savedAt = Date.parse((await loadDraft('add-book'))?.savedAt ?? '');
    expect(savedAt).toBeGreaterThanOrEqual(before);
    expect(savedAt).toBeLessThanOrEqual(Date.now());
  });

  it('has nothing for a form that was never saved', async () => {
    expect(await loadDraft('add-book')).toBeUndefined();
  });

  it('replaces the earlier draft of the same form', async () => {
    await saveDraft('add-book', { title: 'Dune' });
    await saveDraft('add-book', { title: 'Emma' });

    expect((await loadDraft('add-book'))?.value).toEqual({ title: 'Emma' });
  });

  it('keeps drafts of different forms apart', async () => {
    await saveDraft('add-book', 'a');
    await saveDraft('edit-book', 'b');
    await clearDraft('add-book');

    expect(await loadDraft('add-book')).toBeUndefined();
    expect((await loadDraft('edit-book'))?.value).toBe('b');
  });

  it('swallows a write that fails after the database opened', async () => {
    await saveDraft('add-book', 'kept');

    await expect(saveDraft('add-book', { notCloneable: () => 'x' })).resolves.toBeUndefined();
    expect((await loadDraft('add-book'))?.value).toBe('kept');
  });

  it('degrades to no drafts when IndexedDB cannot be opened', async () => {
    vi.stubGlobal('indexedDB', undefined);

    await expect(saveDraft('add-book', 'a')).resolves.toBeUndefined();
    await expect(loadDraft('add-book')).resolves.toBeUndefined();
    await expect(clearDraft('add-book')).resolves.toBeUndefined();
  });
});
