import { openDB, type IDBPDatabase } from 'idb';

export const draftDatabaseName = 'bookcase-drafts';
export const draftDatabaseVersion = 1;
export const draftStoreName = 'drafts';

interface StoredDraft {
  value: unknown;
  savedAt: string;
}

// A draft is a convenience, never a reason for a form to fail: when IndexedDB
// cannot be opened or written (private mode, quota, no IndexedDB at all) the
// operation answers the fallback and the form carries on without drafts.
async function withDrafts<T>(operation: (db: IDBPDatabase) => Promise<T>, fallback: T): Promise<T> {
  let db: IDBPDatabase | null = null;
  try {
    db = await openDB(draftDatabaseName, draftDatabaseVersion, {
      upgrade(upgrading) {
        upgrading.createObjectStore(draftStoreName);
      },
    });
    return await operation(db);
  } catch {
    return fallback;
  } finally {
    db?.close();
  }
}

export async function saveDraft(form: string, value: unknown): Promise<void> {
  const draft: StoredDraft = { value, savedAt: new Date().toISOString() };
  await withDrafts(async (db) => {
    await db.put(draftStoreName, draft, form);
  }, undefined);
}

export async function loadDraft<T>(form: string): Promise<T | undefined> {
  return withDrafts(async (db) => {
    const draft = (await db.get(draftStoreName, form)) as StoredDraft | undefined;
    return draft?.value as T | undefined;
  }, undefined);
}

export async function clearDraft(form: string): Promise<void> {
  await withDrafts(async (db) => {
    await db.delete(draftStoreName, form);
  }, undefined);
}
