// The retired Vue worker, served at /app/sw.js (see VueAppHosting). Browsers
// that installed the Vue app under /app/ fetch this on their next update
// check. It takes over at once, deletes the old /app/ worker's caches,
// unregisters itself and reloads each window it controlled; /app/ addresses
// redirect to the root, where the Vue app registers its own worker (/sw.js).
//
// Every worker on the origin shares one Cache Storage. Workbox names its
// caches after the registration's scope (workbox-precache-v2-https://host/app/),
// so only caches ending in this worker's scope are deleted: the root Vue
// worker's caches end in https://host/, and the Blazor worker's
// (booktracker-v4, booktracker-catalog-v1) carry no scope at all.

self.addEventListener('install', () => {
    self.skipWaiting();
});

self.addEventListener('activate', event => {
    event.waitUntil((async () => {
        const scope = self.registration.scope;
        const keys = await caches.keys();
        await Promise.all(keys
            .filter(k => k.startsWith('workbox-') && k.endsWith(scope))
            .map(k => caches.delete(k)));
        await self.registration.unregister();
        const windows = await self.clients.matchAll({ type: 'window' });
        await Promise.all(windows.map(client => client.navigate(client.url)));
    })());
});
