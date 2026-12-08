// The retired root service worker, served at /service-worker.js (see
// LegacyAppHosting). Browsers that installed the Blazor app's worker at the
// root scope fetch this on their next update check. It takes over at once,
// deletes every cache except the bookshop catalog cache, unregisters itself
// and reloads each window it controlled, so those pages load from the network
// and pick up the Blazor app's worker under /legacy/.

const CATALOG_CACHE = 'booktracker-catalog-v1';

self.addEventListener('install', () => {
    self.skipWaiting();
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const keys = await caches.keys();
        await Promise.all(keys.filter(k => k !== CATALOG_CACHE).map(k => caches.delete(k)));
        await self.registration.unregister();
        const windows = await self.clients.matchAll({ type: 'window' });
        await Promise.all(windows.map(client => client.navigate(client.url)));
    })());
});
