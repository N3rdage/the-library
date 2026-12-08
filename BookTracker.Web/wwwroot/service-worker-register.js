// Registers the BookTracker service worker. Kept as a separate file so it
// can be referenced via @Assets[] in App.razor (so the registration stub
// itself is cache-busted per deploy); the service-worker.js URL it points
// at is deliberately left unversioned — browsers need a stable URL to
// detect updates. Both the worker and its scope resolve against the
// document base, so the worker is /legacy/service-worker.js with scope /legacy/.
if ('serviceWorker' in navigator) {
    window.addEventListener('load', () => {
        const scriptUrl = new URL('service-worker.js', document.baseURI);
        const scope = new URL('./', document.baseURI).pathname;
        navigator.serviceWorker.register(scriptUrl, { scope }).catch(err => {
            console.warn('Service worker registration failed:', err);
        });
    });
}
