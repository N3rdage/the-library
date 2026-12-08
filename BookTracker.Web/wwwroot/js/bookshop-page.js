// bookshop-page.js — page-specific glue for /bookshop.
//
// Responsibility: wire DOM events on the /bookshop page to
// window.catalogCache (IndexedDB) + window.BarcodeScanner. Pure JS,
// no Blazor dependency — the page has no Blazor circuit even when
// online (it inherits the project's InteractiveServer rendermode but
// uses no @onclick / @bind / @code), so everything has to flow
// through native DOM events. Loaded globally from App.razor; gates
// itself on path so non-/bookshop pages pay nothing but the script
// download.

(function () {
    // Page links resolve against the document base, so the app works under a path base.
    function pageUrl(path) {
        return new URL(path, document.baseURI).pathname;
    }

    function isBookshopPage() {
        return window.location.pathname.toLowerCase().startsWith(pageUrl('bookshop').toLowerCase());
    }

    function $(id) { return document.getElementById(id); }

    // HTML escape — all dynamic strings (titles, author names, ISBNs)
    // pass through this before being injected into innerHTML. Cheap
    // belt-and-braces against a malformed catalog row taking out the
    // page; the snapshot endpoint already returns plain JSON, so the
    // realistic risk is a quote / angle bracket in a book title.
    function esc(s) {
        if (s == null) return '';
        return String(s)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function showError(msg) {
        const el = $('bookshop-scanner-error');
        if (!el) return;
        el.textContent = msg;
        el.classList.remove('d-none');
    }

    function clearError() {
        const el = $('bookshop-scanner-error');
        if (!el) return;
        el.textContent = '';
        el.classList.add('d-none');
    }

    function setScannerActive(active) {
        const toggle = $('bookshop-scan-toggle');
        const panel = $('bookshop-scanner-panel');
        if (!toggle || !panel) return;
        const idle = toggle.querySelector('[data-state="idle"]');
        const live = toggle.querySelector('[data-state="active"]');
        if (active) {
            toggle.classList.remove('btn-primary');
            toggle.classList.add('btn-danger');
            idle.classList.add('d-none');
            live.classList.remove('d-none');
            panel.classList.remove('d-none');
        } else {
            toggle.classList.remove('btn-danger');
            toggle.classList.add('btn-primary');
            idle.classList.remove('d-none');
            live.classList.add('d-none');
            panel.classList.add('d-none');
        }
    }

    let scannerActive = false;
    let currentMode = 'scan'; // 'scan' | 'author'

    // Debounce factory — used by the author search input so the
    // IndexedDB lookup only fires after typing pauses. 250ms feels
    // responsive; the author store walk is sub-millisecond at the
    // 3000-books target so the bound is purely keystroke-rate.
    function debounce(fn, ms) {
        let t;
        return function (...args) {
            clearTimeout(t);
            t = setTimeout(() => fn.apply(this, args), ms);
        };
    }

    function setMode(mode) {
        if (mode === currentMode) return;
        currentMode = mode;

        const tabScan = $('bookshop-tab-scan');
        const tabAuthor = $('bookshop-tab-author');
        const paneScan = $('bookshop-mode-scan');
        const paneAuthor = $('bookshop-mode-author');
        if (!tabScan || !tabAuthor || !paneScan || !paneAuthor) return;

        const scan = mode === 'scan';
        tabScan.setAttribute('aria-selected', String(scan));
        tabScan.tabIndex = scan ? 0 : -1;
        tabAuthor.setAttribute('aria-selected', String(!scan));
        tabAuthor.tabIndex = scan ? -1 : 0;

        if (scan) {
            tabScan.classList.remove('btn-outline-primary'); tabScan.classList.add('btn-primary');
            tabAuthor.classList.remove('btn-primary'); tabAuthor.classList.add('btn-outline-primary');
            paneScan.classList.remove('d-none');
            paneAuthor.classList.add('d-none');
        } else {
            tabAuthor.classList.remove('btn-outline-primary'); tabAuthor.classList.add('btn-primary');
            tabScan.classList.remove('btn-primary'); tabScan.classList.add('btn-outline-primary');
            paneAuthor.classList.remove('d-none');
            paneScan.classList.add('d-none');

            // Switching off Scan mid-scan would otherwise leave the
            // camera running invisibly behind the Author pane. Stop
            // the scanner explicitly; the user can re-open it on
            // returning to Scan mode.
            if (scannerActive) {
                stopScanner();
            }
        }
    }

    async function startScanner() {
        clearError();
        scannerActive = true;
        setScannerActive(true);

        try {
            await window.BarcodeScanner.startJs(
                'bookshop-barcode-reader',
                onBarcodeScanned,
                onScannerError
            );
        } catch (err) {
            scannerActive = false;
            setScannerActive(false);
            showError('Camera error: ' + (err && err.toString ? err.toString() : err));
        }
    }

    async function stopScanner() {
        scannerActive = false;
        setScannerActive(false);
        try { await window.BarcodeScanner.stop(); } catch { /* ignore */ }
    }

    async function onBarcodeScanned(decodedText) {
        // Stop the scanner on a successful scan — same UX as
        // /shopping. Avoids re-firing while the user reads the result.
        await stopScanner();
        const isbn = (decodedText || '').trim();
        if (!isbn) return;
        await lookupAndRender(isbn);
    }

    function onScannerError(err) {
        scannerActive = false;
        setScannerActive(false);
        showError('Camera error: ' + err);
    }

    async function manualLookup() {
        const input = $('bookshop-isbn-input');
        if (!input) return;
        const raw = (input.value || '').trim();
        // Strip non-alphanumeric (allow trailing X for ISBN-10 check
        // digits) so "978-0-553-28789-9" pasted from a website still
        // resolves. The cache stores ISBNs unhyphenated.
        const cleaned = raw.replace(/[^0-9Xx]/g, '');
        if (cleaned.length < 10 || cleaned.length > 13) {
            renderResult({
                kind: 'error',
                message: 'Enter a 10- or 13-digit ISBN.'
            });
            return;
        }
        await lookupAndRender(cleaned);
    }

    async function lookupAndRender(isbn) {
        try {
            const book = await window.catalogCache.lookupByIsbn(isbn);
            if (book) {
                renderResult({ kind: 'found', isbn, book });
            } else {
                renderResult({ kind: 'notfound', isbn });
            }
        } catch (err) {
            renderResult({
                kind: 'error',
                message: 'Lookup failed: ' + (err && err.message ? err.message : err)
            });
        }
    }

    function renderStarRow(rating) {
        const n = Math.min(5, Math.floor(Number(rating)) || 0);
        if (n < 1) return '';
        const filled = '★'.repeat(n);
        const empty = '☆'.repeat(5 - n);
        return `<span class="text-warning" aria-label="Rating ${n} of 5">${filled}<span class="text-muted">${empty}</span></span>`;
    }

    function renderResult(result) {
        const container = $('bookshop-result');
        if (!container) return;

        if (result.kind === 'error') {
            container.innerHTML = `
                <div class="card border-warning">
                    <div class="card-body">
                        <div class="alert alert-warning mb-0 py-2">${esc(result.message)}</div>
                    </div>
                </div>`;
            return;
        }

        if (result.kind === 'notfound') {
            container.innerHTML = `
                <div class="card">
                    <div class="card-body text-center">
                        <span class="badge bg-secondary fs-6 mb-2">Not in your library</span>
                        <p class="text-muted small mb-2">ISBN <span class="font-monospace">${esc(result.isbn)}</span> isn't in your collection.</p>
                        <div class="d-flex gap-2 justify-content-center flex-wrap">
                            <a href="${pageUrl('books/add')}" class="btn btn-primary btn-sm">Add to library</a>
                            <a href="${pageUrl('shopping')}" class="btn btn-outline-secondary btn-sm">Add to wishlist</a>
                        </div>
                        <p class="text-muted small mt-2 mb-0">(both require an online connection)</p>
                    </div>
                </div>`;
            return;
        }

        // Found
        const b = result.book;
        const status = b.status != null ? String(b.status) : '';
        const authorNames = window.catalogCache.authorRoleNames(b);
        const authorLine = authorNames.length > 1
            ? authorNames.join(', ')
            : (b.primaryAuthor || '');
        const ratingHtml = renderStarRow(b.rating);
        const statusBadge = status ? `<span class="badge bg-light text-dark border ms-1">${esc(status)}</span>` : '';

        container.innerHTML = `
            <div class="card border-success">
                <div class="card-body">
                    <span class="badge bg-success mb-2">In your library</span>
                    <div class="fw-semibold fs-5">${esc(b.title || '(untitled)')}</div>
                    <div class="text-muted">${esc(authorLine)}</div>
                    <div class="mt-1">${ratingHtml}${statusBadge}</div>
                    <div class="text-muted small mt-2">ISBN: <span class="font-monospace">${esc(result.isbn)}</span></div>
                    <div class="mt-3">
                        <a href="${pageUrl('books/' + encodeURIComponent(b.id))}" class="btn btn-outline-primary btn-sm"
                           aria-label="Open in app: ${esc(b.title || '(untitled)')}">Open in app <span aria-hidden="true">→</span></a>
                    </div>
                </div>
            </div>`;
    }

    // -- Author mode -----------------------------------------------

    async function runAuthorSearch(query) {
        const container = $('bookshop-author-results');
        if (!container) return;

        const trimmed = (query || '').trim();
        if (trimmed.length < 2) {
            // Avoid surfacing a 20-row alphabetised dump on single
            // keystrokes; the catalog has hundreds of authors.
            container.innerHTML = `<div class="text-muted small px-2">Type 2+ characters to search.</div>`;
            return;
        }

        let rows;
        try {
            rows = await window.catalogCache.searchAuthors(trimmed, 20);
        } catch (err) {
            container.innerHTML = `
                <div class="alert alert-warning py-2 small mb-0">
                    Search failed: ${esc(err && err.message ? err.message : String(err))}
                </div>`;
            return;
        }

        if (!rows || rows.length === 0) {
            container.innerHTML = `<div class="text-muted small px-2">No authors match "${esc(trimmed)}".</div>`;
            return;
        }

        const items = rows.map(a => `
            <button type="button"
                    class="list-group-item list-group-item-action d-flex justify-content-between align-items-center"
                    data-canonical-id="${esc(a.canonicalId)}"
                    data-author-name="${esc(a.name)}">
                <span>${esc(a.name)}</span>
                <span class="badge bg-secondary rounded-pill">${esc(a.bookCount)}</span>
            </button>`).join('');
        container.innerHTML = `<div class="list-group">${items}</div>`;
    }

    async function showBooksForAuthor(canonicalId, authorName) {
        const wrap = $('bookshop-author-books-wrap');
        const title = $('bookshop-author-books-title');
        const list = $('bookshop-author-books');
        const searchCard = $('bookshop-author-search-card');
        const results = $('bookshop-author-results');
        if (!wrap || !title || !list) return;

        title.textContent = authorName || '(unknown)';
        list.innerHTML = `<div class="text-muted small px-2">Loading…</div>`;

        // Hide the search card + results while the books pane is
        // open. They stay in the DOM so Back can restore them
        // without re-running the search.
        if (searchCard) searchCard.classList.add('d-none');
        if (results) results.classList.add('d-none');
        wrap.classList.remove('d-none');

        let books;
        try {
            books = await window.catalogCache.lookupByAuthor(canonicalId);
        } catch (err) {
            list.innerHTML = `
                <div class="alert alert-warning py-2 small mb-0">
                    Lookup failed: ${esc(err && err.message ? err.message : String(err))}
                </div>`;
            return;
        }

        if (!books || books.length === 0) {
            list.innerHTML = `<div class="text-muted small px-2">No books credited to this author in the cache.</div>`;
            return;
        }

        const cards = books.map(b => {
            const status = b.status != null ? String(b.status) : '';
            const ratingHtml = renderStarRow(b.rating);
            const statusBadge = status ? `<span class="badge bg-light text-dark border ms-1">${esc(status)}</span>` : '';
            return `
                <div class="card mb-2">
                    <div class="card-body py-2">
                        <div class="fw-semibold">${esc(b.title || '(untitled)')}</div>
                        <div class="small mt-1">${ratingHtml}${statusBadge}</div>
                        <a href="${pageUrl('books/' + encodeURIComponent(b.id))}"
                           class="btn btn-outline-primary btn-sm mt-2"
                           aria-label="Open in app: ${esc(b.title || '(untitled)')}">Open in app <span aria-hidden="true">→</span></a>
                    </div>
                </div>`;
        }).join('');
        list.innerHTML = cards;
    }

    function backToAuthorList() {
        const wrap = $('bookshop-author-books-wrap');
        const searchCard = $('bookshop-author-search-card');
        const results = $('bookshop-author-results');
        if (wrap) wrap.classList.add('d-none');
        if (searchCard) searchCard.classList.remove('d-none');
        if (results) results.classList.remove('d-none');
        const input = $('bookshop-author-search');
        if (input) input.focus();
    }

    function formatRelative(iso) {
        if (!iso) return 'never';
        const then = new Date(iso).getTime();
        if (isNaN(then)) return 'unknown';
        const diff = Date.now() - then;
        const mins = Math.floor(diff / 60000);
        if (mins < 1) return 'just now';
        if (mins < 60) return `${mins}m ago`;
        const hours = Math.floor(mins / 60);
        if (hours < 24) return `${hours}h ago`;
        const days = Math.floor(hours / 24);
        return `${days}d ago`;
    }

    const STALE_DAYS_THRESHOLD = 7;

    function daysSince(iso) {
        if (!iso) return null;
        const then = new Date(iso).getTime();
        if (isNaN(then)) return null;
        return Math.floor((Date.now() - then) / (24 * 60 * 60 * 1000));
    }

    function isOffline() {
        return (typeof navigator !== 'undefined' && navigator.onLine === false);
    }

    function setOfflineBanner(visible) {
        const banner = $('bookshop-offline-banner');
        if (!banner) return;
        if (visible) banner.classList.remove('d-none');
        else banner.classList.add('d-none');
    }

    function setStaleWarning(days) {
        const warn = $('bookshop-stale-warning');
        const span = $('bookshop-stale-days');
        if (!warn) return;
        if (days != null && days >= STALE_DAYS_THRESHOLD) {
            if (span) span.textContent = String(days);
            warn.classList.remove('d-none');
        } else {
            warn.classList.add('d-none');
        }
    }

    function setAuthPrompt(visible) {
        const el = $('bookshop-auth-prompt');
        if (!el) return;
        if (visible) el.classList.remove('d-none');
        else el.classList.add('d-none');
    }

    // Transient toast — appended to the fixed host, auto-dismissed
    // after 3s with a fade-out. Plain DOM rather than a Bootstrap
    // toast instance because the page deliberately avoids depending
    // on Bootstrap JS APIs (the page must keep working when offline,
    // and Bootstrap.Toast.dispose has bitten the project before).
    function showToast(message, kind) {
        const host = $('bookshop-toast-host');
        if (!host) return;
        const colorClass = kind === 'success' ? 'bg-success'
            : kind === 'error' ? 'bg-danger'
            : 'bg-secondary';
        const toast = document.createElement('div');
        toast.className = `${colorClass} text-white px-3 py-2 rounded shadow-sm mb-2`;
        toast.style.maxWidth = '90vw';
        toast.style.pointerEvents = 'auto';
        toast.style.transition = 'opacity 300ms';
        toast.textContent = message;
        host.appendChild(toast);
        setTimeout(() => {
            toast.style.opacity = '0';
            setTimeout(() => toast.remove(), 320);
        }, 2700);
    }

    async function refreshFooter() {
        const meta = $('bookshop-meta');
        if (!meta) return;
        setOfflineBanner(isOffline());
        try {
            const m = await window.catalogCache.getMeta();
            if (!m || !m.syncedAt) {
                meta.textContent = 'Catalog not synced yet — connect online to sync.';
                setStaleWarning(null);
                return;
            }
            const syncStr = formatRelative(m.syncedAt);
            meta.textContent = `Catalog: ${m.bookCount || 0} books · synced ${syncStr}`;
            setStaleWarning(daysSince(m.syncedAt));
        } catch (err) {
            meta.textContent = 'Catalog status unavailable.';
            setStaleWarning(null);
        }
    }

    async function init() {
        if (!isBookshopPage()) return;

        // Idempotent guard. init() can fire from two sources — the
        // module's DOMContentLoaded handler (cold direct-URL load,
        // SW-served offline HTML) AND from the page's
        // OnAfterRenderAsync (Blazor-SPA navigation patches the DOM
        // without firing DOMContentLoaded). We don't want to attach
        // event listeners twice; the sentinel attribute on the toggle
        // is a stable proxy for "this DOM has already been wired."
        // Note: Blazor in-app nav replaces the DOM, so the sentinel
        // disappears when leaving and reappearing — re-init is correct.
        const toggle = $('bookshop-scan-toggle');
        if (toggle && toggle.dataset.bookshopInitialized === '1') {
            // Already wired this DOM. Just refresh the footer in case
            // syncedAt has moved on.
            await refreshFooter();
            return;
        }

        // Init the cache. If offline + first-ever visit this throws
        // internally and surfaces empty results — the user sees the
        // "not synced yet" footer message and can't look anything up,
        // which is the correct state.
        try {
            await window.catalogCache.init();
        } catch (err) {
            console.warn('[bookshop] catalog init failed:', err);
        }

        await refreshFooter();

        if (toggle) {
            toggle.addEventListener('click', async () => {
                if (scannerActive) {
                    await stopScanner();
                } else {
                    await startScanner();
                }
            });
            toggle.dataset.bookshopInitialized = '1';
        }

        const lookup = $('bookshop-isbn-lookup');
        if (lookup) {
            lookup.addEventListener('click', () => { manualLookup(); });
        }

        const input = $('bookshop-isbn-input');
        if (input) {
            input.addEventListener('keyup', (e) => {
                if (e.key === 'Enter') manualLookup();
            });
        }

        const refreshBtn = $('bookshop-refresh');
        if (refreshBtn) {
            refreshBtn.addEventListener('click', () => doRefresh(refreshBtn));
        }

        // Mode tabs.
        const tabScan = $('bookshop-tab-scan');
        const tabAuthor = $('bookshop-tab-author');
        if (tabScan) tabScan.addEventListener('click', () => setMode('scan'));
        if (tabAuthor) tabAuthor.addEventListener('click', () => setMode('author'));

        // Tab keyboard pattern: arrows and Home/End move focus and
        // select, so only the selected tab sits in the tab order.
        const tablist = tabScan && tabScan.parentElement;
        if (tablist && tabAuthor) {
            tablist.addEventListener('keydown', (e) => {
                const keys = { ArrowLeft: 'scan', ArrowRight: 'author', Home: 'scan', End: 'author' };
                let mode = keys[e.key];
                if (!mode) return;
                if (e.key === 'ArrowLeft' && currentMode === 'scan') mode = 'author';
                if (e.key === 'ArrowRight' && currentMode === 'author') mode = 'scan';
                e.preventDefault();
                setMode(mode);
                (mode === 'scan' ? tabScan : tabAuthor).focus();
            });
        }

        // Author search — debounced. The wrapper is created once per
        // init so each call resets its own timer.
        const authorInput = $('bookshop-author-search');
        if (authorInput) {
            const debounced = debounce((q) => runAuthorSearch(q), 250);
            authorInput.addEventListener('input', (e) => debounced(e.target.value));
            authorInput.addEventListener('keyup', (e) => {
                if (e.key === 'Enter') runAuthorSearch(authorInput.value);
            });
        }

        // Author result delegation — clicking a row drills into that
        // canonical's books. Read canonicalId + name from data
        // attributes so the renderer doesn't need to re-pass state.
        const authorResults = $('bookshop-author-results');
        if (authorResults) {
            authorResults.addEventListener('click', (e) => {
                const btn = e.target.closest('[data-canonical-id]');
                if (!btn) return;
                const id = parseInt(btn.dataset.canonicalId, 10);
                const name = btn.dataset.authorName || '';
                if (!isNaN(id)) showBooksForAuthor(id, name);
            });
        }

        const back = $('bookshop-author-back');
        if (back) back.addEventListener('click', backToAuthorList);

        // Online/offline transitions update the footer label, the
        // offline banner, and (via refreshFooter) the relative-time
        // string + stale warning. Bound to window once; subsequent
        // inits skip via the sentinel guard above. visibilitychange
        // catches the case where the tab was hidden during a
        // network state change — without it, returning to the tab
        // shows yesterday's online/offline state until the next
        // user interaction.
        window.addEventListener('online', refreshFooter);
        window.addEventListener('offline', refreshFooter);
        document.addEventListener('visibilitychange', () => {
            if (!document.hidden) refreshFooter();
        });
    }

    async function doRefresh(btn) {
        // The fetch path through catalog-cache.refresh() bypasses the
        // SW's stale-while-revalidate via the X-Catalog-Refresh header
        // — so this trip both updates the SW cache and repopulates
        // IndexedDB on the same call. Footer reflects new data
        // immediately on success.
        btn.disabled = true;
        btn.setAttribute('aria-busy', 'true');
        const idle = btn.querySelector('[data-state="idle"]');
        const busy = btn.querySelector('[data-state="busy"]');
        if (idle) idle.classList.add('d-none');
        if (busy) busy.classList.remove('d-none');
        setAuthPrompt(false);
        try {
            await window.catalogCache.refresh();
            await refreshFooter();
            showToast('Catalog refreshed', 'success');
        } catch (err) {
            if (err && err.code === 'auth-expired') {
                // Show the inline sign-in CTA instead of a toast
                // shouting an opaque error. Footer stays on its
                // last-known state so the user keeps seeing the
                // info they had.
                setAuthPrompt(true);
                showToast('Sign-in expired', 'error');
            } else if (isOffline()) {
                showToast('Offline — can\'t refresh', 'error');
            } else {
                const msg = err && err.message ? err.message : String(err);
                showToast('Refresh failed: ' + msg, 'error');
            }
        } finally {
            btn.disabled = false;
            btn.setAttribute('aria-busy', 'false');
            if (idle) idle.classList.remove('d-none');
            if (busy) busy.classList.add('d-none');
        }
    }

    // Self-init. Loaded globally from App.razor; on non-/bookshop
    // pages the isBookshopPage() guard makes init() a no-op.
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    // Expose for DevTools poking — same pattern as catalogCache.
    window.BookshopPage = { init };
})();
