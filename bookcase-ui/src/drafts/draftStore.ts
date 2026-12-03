import { openDB, type IDBPDatabase } from 'idb';

export const draftDatabaseName = 'bookcase-drafts';
export const draftDatabaseVersion = 1;
export const draftStoreName = 'drafts';

interface StoredDraft {
  value: unknown;
  savedAt: string;
}

// A failed open (private mode, quota, no IndexedDB) leaves the app without
// drafts rather than failing the form that wanted one.
async function openDrafts(): Promise<IDBPDatabase | null> {
  try {
    return await openDB(draftDatabaseName, draftDatabaseVersion, {
      upgrade(db) {
        db.createObjectStore(draftStoreName);
      },
    });
  } catch {
    return null;
  }
}

export async function saveDraft(form: string, value: unknown): Promise<void> {
  const db = await openDrafts();
  if (db === null) {
    return;
  }
  const draft: StoredDraft = { value, savedAt: new Date().toISOString() };
  await db.put(draftStoreName, draft, form);
  db.close();
}

export async function loadDraft<T>(form: string): Promise<T | undefined> {
  const db = await openDrafts();
  if (db === null) {
    return undefined;
  }
  const draft = (await db.get(draftStoreName, form)) as StoredDraft | undefined;
  db.close();
  return draft?.value as T | undefined;
}

export async function clearDraft(form: string): Promise<void> {
  const db = await openDrafts();
  if (db === null) {
    return;
  }
  await db.delete(draftStoreName, form);
  db.close();
}
