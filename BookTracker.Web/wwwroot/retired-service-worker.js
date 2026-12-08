// The retired root service worker, served at /service-worker.js (see
// LegacyAppHosting). Browsers that installed the Blazor app's worker at the
// root scope fetch this on their next update check. It takes over at once,
// unregisters itself and reloads each window it controlled, so those pages
// load from the network: the Vue app at the root, which registers its own
// worker (/sw.js), and the Blazor app's worker under /legacy/.
//
// Every worker on the origin shares one Cache Storage, so this deletes only
// the Blazor worker's own old asset caches (booktracker-vN before the current
// one). It keeps the current asset cache, which the worker under /legacy/
// uses, the bookshop catalog cache and every Vue (workbox-) cache.

const LEGACY_CACHE = 'booktracker-v4';
const CATALOG_CACHE = 'booktracker-catalog-v1';

self.addEventListener('install', () => {
    self.skipWaiting();
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const keys = await caches.keys();
        await Promise.all(keys
            .filter(k => k.startsWith('booktracker-') && k !== LEGACY_CACHE && k !== CATALOG_CACHE)
            .map(k => caches.delete(k)));
        await self.registration.unregister();
        const windows = await self.clients.matchAll({ type: 'window' });
        await Promise.all(windows.map(client => client.navigate(client.url)));
    })());
});
