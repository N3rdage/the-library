# ADR: Bookcase's interface moves to a Vue front end over an HTTP API

**Status:** accepted. **Surface:** Bookcase web + PWA mobile. Bookshelf is unchanged.

## Context

Bookcase is a single-user catalogue used mostly on a phone: in shops, with the camera, on a poor signal. Blazor's Interactive Server mode keeps every page's state on the server behind a live SignalR connection. A phone drops that connection whenever the tab goes to the background (opening the camera, switching apps, locking the screen), and the page loses what was on it. `/bookshop` already works around this with hand-written JavaScript and IndexedDB, outside Blazor.

The choice is made on fit, as if starting today: what exists, and the cost of moving, are not reasons either way.

## Decision

Bookcase's interface becomes a Vue app that runs in the browser and talks to the server over HTTP. The server keeps the domain: `BookTracker.Application`'s commands and queries, reached through `IDispatcher`, behind HTTP endpoints. Both front ends run side by side, and pages move one at a time.

## 1. Stack

- **Vue 3** with `<script setup>` single-file components, **TypeScript** (strict), **Vite**.
- **Vue Router** and **Pinia** (Vue's official router and state store).
- **Vitest** with **@vue/test-utils** for logic and components; **Playwright** for the few browser tests (section 8).
- **vite-plugin-pwa** (Workbox underneath) for the manifest and the service worker.
- **ESLint** with the official Vue and TypeScript configs, warnings treated as errors (as `TreatWarningsAsErrors` is for C#), and **vue-tsc** for type checks.
- **Vuetify 3** replaces MudBlazor. Both are Material Design libraries with the same components the app uses (dialogs, autocomplete with chips, date pickers, tables, snackbars), so pages carry over one-for-one, and Vuetify's keyboard and screen-reader behaviour comes tested. Considered and not chosen: building our own components (dialogs and comboboxes that work with a screen reader are a project of their own) and PrimeVue (a different visual language; every page would need restyling).
- **openapi-typescript** and **openapi-fetch** (section 2), and **idb**, a small promise wrapper over IndexedDB (section 5).
- Barcodes: the browser's `BarcodeDetector` where it exists (Chrome on Android, Drew's phone), with **html5-qrcode**, already used by the Blazor app, as the fallback.

Nothing else without a line in the PR saying why.

**Style guide.** The palette, type scale, spacing and corner radius in `docs/STYLE-GUIDE.md` become one Vuetify theme plus CSS custom properties in a single tokens file, the way `BookTrackerTheme.cs` holds them for MudBlazor today. The style guide names that file as the Web source of truth when the Blazor theme is removed. Component patterns (primary and brass buttons, cards, result cards) become small wrapper components over Vuetify, one per pattern.

## 2. The server is an API

- Endpoints live in `BookTracker.Web/Api/<Area>Endpoints.cs` as Minimal APIs, the existing convention. A group per area: `/api/books`, `/api/lookups`, `/api/wishlist`, and so on.
- Each endpoint makes one `IDispatcher` call. The request body is the command or query record itself where its shape is fit for the wire, otherwise a request record mapped onto it in the endpoint. The response is the query's read-model record. No logic lives in an endpoint beyond that mapping.
- Errors are RFC 7807 problem details from one place: a malformed request is `400` (validation problem, field by field), `NotFoundException` is `404`, `DomainRuleException` is `409` with the rule's message, which the UI shows as it stands.
- Types: ASP.NET Core's built-in OpenAPI document (`Microsoft.AspNetCore.OpenApi`, served only in Development and tests). The document is committed as `bookcase-ui/src/api/openapi.json`, and `openapi-typescript` generates `schema.d.ts` from it. A C# test compares the served document with the committed one and fails with the command to refresh it; `vue-tsc` then fails any page that no longer matches. `openapi-fetch` makes the typed calls.
- The existing `/api/catalog-snapshot`, `/api/wishlist-snapshot` and `/api/online/*` stay as they are: Bookshelf depends on them.

## 3. Where the app lives

- Source: `bookcase-ui/` at the repo root, its own `package.json` and lockfile. It is not a .NET project and `dotnet build` does not touch it, so the C# gates need no Node.
- Vite builds to `BookTracker.Web/wwwroot/app/` (gitignored) with base path `/app/`. Bookcase serves those files on the same origin, so Easy Auth's cookie covers both front ends and there is no CORS. `/app/{**path}` falls back to `app/index.html` for client-side routes, and `index.html` is served with `no-cache` so a deploy takes effect at once.
- Order of a build: `npm ci && npm run build` in `bookcase-ui/`, then `dotnet publish`, so the static-assets pipeline picks the files up.
- Local development: `dotnet watch` for the server and `npm run dev` for Vite, which proxies `/api` and `/.auth` to Kestrel.
- When every page has moved, the Vue app moves from `/app/` to `/` and the Blazor host goes (section 7).
- The Vue app gets its own Content-Security-Policy header, with no `'unsafe-inline'` or `'unsafe-eval'` in `script-src`: compiled single-file components need neither. The Blazor pages get a nonce-based policy from `SecurityHeaders`, which leaves `/app/` alone.

## 4. Sign-in

Easy Auth stays exactly as configured; no change to the app registration or `infra/`.

- On start the app reads `/.auth/me` for the signed-in user. A `404` there means local development without Easy Auth.
- Every API call sends `X-Requested-With: XMLHttpRequest`, so Easy Auth answers an expired session with `401` instead of a redirect to Entra that `fetch` cannot follow. The client also treats a redirected response as signed out, in case the header is not honoured. The spike checks both on staging.
- On a signed-out answer the app tries `/.auth/refresh` once, then sends the whole window to `/.auth/login/aad?post_login_redirect_uri=<current path>`. Nothing entered is lost, because drafts are already in IndexedDB (section 5).
- Every API call that is not a `GET` must carry `X-Requested-With`, checked by an endpoint filter and covered by a test. Another site cannot send that header without a CORS preflight, and Bookcase grants none, so the session cookie cannot be used from elsewhere.
- The manifest link uses `crossorigin="use-credentials"`, so the manifest loads behind Easy Auth without a new entry in its public paths.

This is sign-in handling: the spike's PR waits for Drew's yes after review.

## 5. Offline

Built in this order:

1. **The shell and drafts** (the spike). The service worker, scoped to `/app/`, precaches the built app, so it opens with no signal. Every form saves a draft to IndexedDB as it changes, so the camera, an app switch, a reload or a lost signal loses nothing. Save needs a signal; without one the page says so and keeps the draft.
2. **Reading the catalogue offline.** The `/bookshop` page moves next: the catalogue snapshot in IndexedDB, refreshed through the existing `?since=` delta, answering ISBN scans, author and title search and series gaps with no signal.
3. **Writing offline.** Adding a book and adding to the wishlist (the two things done in a shop) go into an outbox in IndexedDB, replayed in order once the signal is back, each with a client-made id so a replay cannot add twice. A replay the server refuses stays in the outbox with the server's message, for Drew to fix or discard. This needs the server to remember the ids it has seen: a schema change with its own design, settled before this step starts.

Deferred, not planned: editing or deleting offline. Those pages need a signal and say so.

## 6. Bookshelf

Nothing about Bookshelf changes until Drew says so. A properly offline PWA could replace it once these are true on his phone: a scan answers as fast as Bookshelf's, search covers the whole catalogue with no signal, series gaps work offline, and a catalogue several days stale syncs cleanly. When step 2 of section 5 is on staging, Drew compares the two in a shop; replacing Bookshelf is then a `decision` with its own options.

## 7. Migration

- Both front ends are served side by side. Blazor stays at `/`; Vue is under `/app/`. The Vue app stands as its own app at `/app/`: its own shell, navigation, and PWA install with its own name. The Blazor menu carries no link into it. A Vue page links out to the classic Blazor app, clearly marked, for anything not yet moved.
- A Blazor page, its ViewModel and their bUnit tests are removed when Drew accepts its Vue page on staging, not when the Vue page merges.
- **First (the spike):** the landing page and Add book.
- **Then, phone-critical first:** Bookshop (scan and lookup), Book detail (editions, copies, lending), Library list and search, Wishlist, Series and gaps, Loans, Authors, Bulk add, AI assistant, then Duplicates, Tidy-up, Genres, Publishers, Shelf order, and last Help, Manual and Privacy.
- When the last page has moved: Vue moves to `/`, and the Blazor host, MudBlazor, the SignalR circuit, the ViewModels and their tests go. `ARCHITECTURE.md` and `CLAUDE.md` change with each step, describing what then exists.

## 8. Tests and CI

- **Vitest** for logic and components: form rules, the draft store, the API client's sign-in handling, the outbox.
- **C# tests** (`BookTracker.Tests/Api`, real SQL as today) for every endpoint: the request mapping, each error status, and the `X-Requested-With` rule. The handlers keep their existing Application tests.
- **Playwright** only where nothing else can prove it: the service worker opening offline, and a draft surviving a reload. Not a gate, as for the existing E2E tests.

New gates, run locally and in CI: `npm ci`, `npm run lint`, `npm run typecheck`, `npm test`, `npm run build`.

Workflow changes, for the operator session (workflow files are not the agent's):

- `ci.yml`: set up Node (current LTS, action pinned by SHA) and run the five commands above in `bookcase-ui/` before the .NET build.
- `deploy.yml`: the same Node set-up, then `npm ci && npm run build` in `bookcase-ui/` before `dotnet publish`.
- `.github/dependabot.yml` gains an `npm` entry for `bookcase-ui/` (not a workflow; the agent adds it with the spike).

## 9. What is given up

- **One language end to end.** The interface is TypeScript; the domain stays C#. Types cross the boundary through the OpenAPI document, not shared classes.
- **No API surface.** Every page now needs endpoints, and every endpoint is an attack surface to keep tested.
- **The existing component tests.** The bUnit tests go with their pages; Vitest tests replace them page by page.
- **A second toolchain.** Node, npm and their dependency updates sit beside .NET's.
- **A transition with two front ends,** two styles of page, and the menu between them, until the last page moves.

## 10. One origin, not a separate deployment

The Vue app is its own app (section 7), but it is not its own deployment: it is served by Bookcase on the same origin, under `/app/`, behind the same Easy Auth. Drew left the choice to the trade-offs, with a lean towards a separate deployment for the long term; this section records why the same origin stands for now and what would change it.

- **Why the same origin.** The browser holds only Easy Auth's HttpOnly session cookie and never a token, which is the arrangement the IETF's guidance for browser-based apps ranks safest (a backend for the front end, [draft-ietf-oauth-browser-based-apps](https://datatracker.ietf.org/doc/html/draft-ietf-oauth-browser-based-apps)). There are no cross-origin calls, so the `/api` group's cross-site guard stays as it is and no CORS is granted. One deploy and one slot swap move the pages and the API together, so the two cannot drift apart.
- **What a separate deployment would take.** The front end on its own address (a static host, its own staging and production pair), the server as an API only. Sign-in would move into the browser with tokens (MSAL in the page, a scope on the app registration, tokens held in the browser), or a proxy in front to keep the cookie. The API would need CORS for that one origin, and the `/api` cross-site guard would have to admit it. The two releases could then skew, so the API would need to stay compatible with the front end before and after it.
- **What would make it worth doing.** A reason to release the front end without the server, a second consumer that wants the API on its own, or hosting costs that favour a static host. For one user, none of these is true today.
- **What keeps it cheap later.** The Vue app never assumes the Blazor app is beside it: its shell links only to its own pages and marks every link out (section 7). Every server call goes through `src/api/http.ts`, and the API's base address is set in one place (`src/api/client.ts`, from the page's origin), as are the Easy Auth paths (`src/api/http.ts`, `src/api/currentUser.ts`). Three things name `/app/`: the router (through the build's base), `vite.config.ts` (the build's base and output, and the manifest's id, scope and start URL), and sign-in's fallback return path (`fallbackReturnPath` in `src/api/http.ts`). When the last Blazor page goes, the Vue app takes `/` (section 7) and is its own app at this address with no further work.
