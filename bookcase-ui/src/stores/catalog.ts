import { defineStore } from 'pinia';
import { onScopeDispose, ref } from 'vue';
import { SignedOutError } from '../api/http';
import { getCatalogMeta, refreshCatalog, type CatalogMeta } from '../catalog/catalogStore';

export const useCatalogStore = defineStore('catalog', () => {
  const meta = ref<CatalogMeta | undefined>(undefined);
  const loaded = ref(false);
  const refreshing = ref(false);
  const error = ref<string | undefined>(undefined);
  const online = ref(typeof navigator === 'undefined' ? true : navigator.onLine);

  function setOnline() {
    online.value = true;
  }
  function setOffline() {
    online.value = false;
  }

  // Follows the browser's connectivity for as long as the calling scope lives.
  function watchConnectivity(): void {
    online.value = navigator.onLine;
    window.addEventListener('online', setOnline);
    window.addEventListener('offline', setOffline);
    onScopeDispose(() => {
      window.removeEventListener('online', setOnline);
      window.removeEventListener('offline', setOffline);
    });
  }

  async function loadCached(): Promise<void> {
    try {
      meta.value = await getCatalogMeta();
    } catch {
      meta.value = undefined;
    }
    loaded.value = true;
  }

  async function refresh(): Promise<void> {
    if (refreshing.value) return;
    refreshing.value = true;
    error.value = undefined;
    try {
      meta.value = await refreshCatalog();
    } catch (failure) {
      // A SignedOutError means the window is already on its way to sign in.
      if (!(failure instanceof SignedOutError)) {
        error.value = failure instanceof Error ? failure.message : 'The catalogue could not be refreshed.';
      }
    } finally {
      refreshing.value = false;
    }
  }

  return { meta, loaded, refreshing, error, online, watchConnectivity, loadCached, refresh };
});
