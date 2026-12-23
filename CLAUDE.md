# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Environment

**Windows only** for sessions with Drew. All commands in this file and any you suggest must target a Windows shell (PowerShell 7 / Windows PowerShell / `cmd.exe`). Do not use Unix-isms like `/dev/null`, forward-slash-only paths, `export VAR=...`, `&&` chaining habits from bash scripts, or POSIX tools (`grep`, `sed`, `cat`) in instructions. Use `;` to chain in PowerShell, `$env:VAR = "..."` to set env vars, backslashes or quoted forward-slash paths, and `Select-String` / `Get-Content` when a shell tool is needed. The repo path contains a space (`C:\Users\Drew.Work\code\The Library`) — always quote it.

**The one exception: headless orchestrator runs.** An autonomous controlling agent also works in this repo (one PR per backlog issue, independently reviewed and merged by a second GitHub App; its rules live in the private `N3rdage/agentic-gaming` repo, ADR-003). It runs in a Linux container with bash, so the `dotnet`, `git` and `gh` commands here are the same but the shell idioms above do not apply to it, and it never edits this file to say so. Its branches are `agent/<issue>-<slug>`; it cannot run the Integration test category (Testcontainers needs Docker, which its container lacks), so for its PRs the CI job is the integration gate; it never runs the deploy, swap or rotation workflows, and a Bookshelf change that touches the cache schema, the sync format or sign-in waits for Drew's yes after review (see Mobile considerations). Drew's veto on any of its PRs is the `needs-drew` label, a changes-requested review, or the word `hold` in a comment.

## Project

BookTracker is the codebase / namespace umbrella for two apps:

- **Bookcase** — ASP.NET Core Blazor Web App (net11.0, Interactive Server), backed by EF Core + Azure SQL. PWA-installable. Deployed at `books.silly.ninja`.
- **Bookshelf** — .NET MAUI Android companion. Offline-capable in-bookshop tool. Read-only against a slim JSON catalog snapshot served by Bookcase.

AI features (Anthropic / Azure OpenAI / Microsoft Foundry) live in Bookcase.

## Architecture

Ten projects: nine in the solution (`BookTracker.slnx`, the new XML solution format) plus `BookTracker.Mobile`, which sits outside it on purpose:

- **`BookTracker.Web\`** — Blazor Web App host (Bookcase). Owns `Program.cs`, `ProgramSetup.cs`, `appsettings*.json`, Razor components under `Components\` (`App.razor`, `Routes.razor`, `Layout\MainLayout.razor`, pages under `Components\Pages\`), services under `Services\`, and Minimal API endpoints under `Api\`. The whole app is rendered with `@rendermode="InteractiveServer"` set globally via `<Routes>` in `App.razor` — no per-page render-mode attributes. Uses net9+ `MapStaticAssets()` pipeline.
- **`BookTracker.Data\`** — Class library holding `BookTrackerDbContext`, entities in `Models\` (rich aggregates — invariants live on the entity), EF migrations in `Migrations\`, and the `BookUpdatedAtInterceptor` under `Interceptors\`. EF tooling (`Microsoft.EntityFrameworkCore.Tools`) lives here, so migrations run against this project with `BookTracker.Web` as the startup project (so config + connection string resolve).
- **`BookTracker.Application\`** — The DDD/CQRS spine between UI and data. Owns **command** handlers (`ICommandHandler<TCommand>` / `<TCommand,TResult>`; commands marked `ICommand` / `ICommand<TResult>`) **and query** handlers (`IQueryHandler<TQuery,TResult>`; queries marked `IQuery<T>`), plus the read-model projections + formatters. Dispatch goes through a thin hand-rolled **`IDispatcher`** (`Send(ICommand)` / `Query(IQuery<T>)`) — **no MediatR**; handlers are discovered by a convention scan (`AddApplicationLayer()`), so implementing the interface *is* the registration (no explicit list to forget). **New reads and writes belong here, not in a ViewModel** — every display VM dispatches commands and queries only. Queries are read-only `AsNoTracking()` SQL projections to custom read-model records (not `Include` graphs — the heavy lifting stays in SQL, only displayed scalars cross the wire). Authoritative wording: `docs/BACKEND-REFACTOR-DESIGN.md` (conventions C1–C12) + `ARCHITECTURE.md`.
- **`BookTracker.Shared\`** — Wire-format DTO records (`CatalogSnapshot`, `BookSnapshot`, `EditionSnapshot`, `WorkSnapshot`, `AuthorContribution`, `AuthorSnapshot`, `SeriesSnapshot`) under `Catalog\`, `WishlistSnapshot` and `WishlistItemSnapshot` under `Wishlist\`, and the online-lookup records under `Online\`, plus two wire-coupled pure helpers both sides need: `SeriesSlots` (the series gap rule, `Catalog\`) and `OrdinalFormatter` (`Formatting\`). Zero EF dependency so Mobile can reference them without dragging in `BookTracker.Data`. Web projects from EF into these; Mobile + the PWA `/bookshop` deserialise from the same shapes.
- **`BookTracker.Mobile\`** — .NET MAUI Android app (Bookshelf), `net11.0-android`. Pages under `Pages\`. Auth via MSAL public-client against the same Entra app reg as Bookcase's Easy Auth.
- **`BookTracker.Mobile.Cache\`** — sqlite-net-pcl-backed `CatalogCache` library, pure `net11.0`. Exposes `ICatalogCache` with `InitAsync` / `PopulateAsync` / `ApplyDeltaAsync` / `WipeAsync` / `LookupByIsbn` / `LookupByAuthor` / `SearchAuthors` / `GetAliasNames` / `SearchBooksByTitle` / `GetSeriesGaps` / `GetBookEnrichedDetail` / `EnsureCoverCached` / `GetMeta` / `PopulateWishlistAsync` / `GetWishlistAsync` / `MarkBoughtLocallyAsync` / `UnmarkBoughtLocallyAsync` / `IsWishlistedIsbnAsync`. Pure-net11 so it tests cleanly without the MAUI runtime.
- **`BookTracker.Mobile.Cache.Tests\`** + **`BookTracker.Tests\`** — xUnit test projects (see Tests section below).
- **`BookTracker.Tools.SnapshotDump\`** — Console `Exe` (not part of the running app) that dumps the full catalog to a JSON snapshot for offline analysis. Reads `ConnectionStrings__DefaultConnection` from the environment; `--out <path>` / `--source <label>` flags; driven by `infra\dump-prod-to-json.ps1`.
- **`BookTracker.Tools.SetImport\`** — Console `Exe` (not part of the running app) that imports a set file (a partwork or run of volumes, each with its own title, creators and contents) through the Application layer's queries and commands. Dry run by default: it validates the whole file, plans against the database and prints the plan. Reads `ConnectionStrings__DefaultConnection` from the environment; the file's contract is its `README.md`.

Beside the solution, not a .NET project:

- **`bookcase-ui\`** — the Vue front end Bookcase's pages are moving to (`docs/ADR-vue-front-end.md`): Vue 3 + TypeScript strict + Vite, Vue Router, Pinia, Vuetify 3, vite-plugin-pwa, with its own `package.json` and lockfile. Vite builds it into `BookTracker.Web\wwwroot\app\` (gitignored), and `BookTracker.Web\Hosting\VueAppHosting.cs` serves it at the site root `/` from disk (kept out of the static web assets manifest), with `index.html` as the fallback for client routes, `no-cache` on everything but the hashed `assets\`, and the Vue app's own CSP header; with no build, every Vue address is a 404. The root belongs to the Vue app except the server's own paths (`/api`, `/openapi`, `/warmup`, `/.auth`) and the Blazor app, which is served under `/legacy/`; old `/app/` addresses answer with a 302 to the same path at the root. The Vue app is its own app (own shell, and its own PWA install named "Bookcase"): the Blazor app, named "Bookcase (legacy)", does not link into it, and the Vue shell links out to it. Style tokens live in `src\theme\tokens.ts`; every server call goes through `src\api\http.ts`, which handles Easy Auth sign-in (ADR section 4). `dotnet build` and the C# tests need no Node; the deploy runs `npm run build` before `dotnet publish`.

When an arc changes the solution shape (a project, a cross-cutting pattern) update this section in the arc's closing PR — same rule as `ARCHITECTURE.md`.

**DbContext lifetime:** Blazor Server circuits are long-lived while `DbContext` is scoped and not thread-safe. `ProgramSetup.cs` registers `AddDbContextFactory<BookTrackerDbContext>`; the **Application** layer's handlers inject `IDbContextFactory<T>` and create/dispose a context per operation (`await using var db = await DbFactory.CreateDbContextAsync();`). ViewModels never touch `DbContext` directly — they go through `IDispatcher` (see `BookTracker.Application`). `BookTracker.Tests\Architecture\WebLayeringTests.cs` enforces this across `BookTracker.Web`, allowing only `ProgramSetup`, `WarmupEndpoints`, `CoverMirrorBackgroundService`, `CoverMirrorQueue` and `EditionFormatBackfillService`. Do **not** switch back to `AddDbContext` + direct injection.

Entity model: `Book` (Title, `BookStatus`, Rating, Notes, DateAdded, DefaultCoverArtUrl, Synopsis + `SynopsisSource`, `BookCollectionState` (NothingSaid/Suspected/NotVerified/Verified/NotACollection: Drew sets the last three from any state through `SetCollectionState`, `FlagAsSuspectedCollection` moves only NothingSaid to Suspected, and a second work through `AttachWork` moves NothingSaid or Suspected to NotVerified), **UpdatedAt** for delta-sync, **DeletedAt** for soft-delete, optional `Series` + SeriesOrder, many-to-many `Works`, one-to-many `Editions`, many-to-many `Tags`), `Work` (Title, Subtitle, AuthorId/Author, FirstPublishedDate, Synopsis + `SynopsisSource` (None/OpenLibrary/GoogleBooks/Trove/Ai/Manual; plain text up to 4000 characters, set through `SetSynopsis` and, from the editors, `ReviseSynopsis`, which keeps the source of unchanged text), many-to-many `Genres`, many-to-many `Books`), `Author` (Name unique, nullable self-FK `CanonicalAuthorId` for pen-name aliases, one-to-many `Works`), `Edition` (filtered-unique nullable Isbn, `BookFormat`, DatePrinted, CoverUrl, Publisher, one-to-many `Copies`, one-to-many `Images`: `EditionImage` with Kind, optional Caption and CopyId, at most 12 per edition, written only through Edition's methods), `Copy` (Condition, DateAcquired, Notes, an optional short Label to tell copies apart, `CopyDisposition` Owned/Donated/Lost/Damaged/Sold with RemovedOn + RemovalNote, written only through `Copy.RemoveFromCollection` / `RestoreToCollection` and not while lent; a removed copy cannot be lent; one-to-many `Loans`), `Loan` (free-text BorrowerName, LentOn, optional DueOn, ReturnedOn null while open; at most one open loan per Copy, written only through `Copy.LendTo` / `Copy.MarkReturned`, and a Book with a copy lent out cannot be deleted), `Genre` (hierarchical with parent/child, many-to-many to Work), `Series` (Name, Author string display-only, `SeriesType` Series/Collection, ExpectedCount, one-to-many `Books`), `Tag` (many-to-many with Book), `Publisher`, and `WishlistItem` (Title, Author, Priority, optional Isbn/Series link); `CoverMirrorState` is cover-mirror bookkeeping outside every aggregate (see Cover storage), and `AiUsage` is AI token bookkeeping outside every aggregate the same way (see AI integration), as are `TidyRun` and `TidyProposal`, the AI tidy-up pass's runs and its suggestions waiting for a yes or no, and `CoverImageHash`, the cover tidy-up's hash of each downloaded cover. The Work refactor sits the abstract creative unit (story / novel / play) above the physical Book grouping — single-Work books are the common case (Add page auto-creates one alongside the Book); compendiums attach extra Works via the Book Detail "Add Work" dialog. Authorship, subtitle, and genres live on the Work; series membership lives on the **Book** (the book is installment N of a publication series — a series of short-story-collection books is unmanageable at Work grain). Pen names: each Work points at a specific Author row; aliases (e.g. Bachman) carry `CanonicalAuthorId` referencing the canonical (King) so aggregations roll up; `/authors` page manages aliases. Find-or-create on save is auto via `AuthorResolver`.

`Book.UpdatedAt` is bumped automatically on every aggregate change by `BookUpdatedAtInterceptor` (a `SaveChangesInterceptor`). A value converter pins `Kind=Utc` on read so cross-timezone clients round-trip the watermark correctly. `Book.DeletedAt` drives soft-delete via a global EF query filter — tombstoned rows are hidden from every normal query, but visible to `IgnoreQueryFilters()` so the catalog snapshot can emit them in `deletedIds[]`. See `ARCHITECTURE.md` for the full surface.

Config convention: connection string name is **`DefaultConnection`**. Dev value lives in `appsettings.Development.json` and points at the Docker SQL container. Prod and staging slots in Azure point at **separate databases** (`booktracker` vs `booktracker-staging` on the same SQL server) via slot-sticky `DefaultConnection` — the slot swap is purely code-shaped and never moves the DB underneath the bits. `appsettings*.json` is **gitignored**; committed templates live alongside them as `appsettings.Example.json` and `appsettings.Development.Example.json` — on a fresh clone, copy each `.Example.json` to the real filename and fill in secrets.

## Branching

**Never commit or push to `main`.** All changes go through a feature branch + PR. Branch-name prefixes: `feat/`, `fix/`, `chore/`, `docs/`, `refactor/` (and `agent/<issue>-<slug>` for the orchestrator's branches). Large features may use sub-branches (`feat/parent/sub-branch`) that PR into the parent feature branch before the parent PRs into `main`. Squash-merge into `main`. See `CONTRIBUTING.md` for full details.

A PR that closes a row of `TODO.md`'s Open table deletes that row in the same PR. The merged PR and its backlog issue are the record of what shipped and when; no shipped list is kept, and documents describe the present rather than their own history.

Before starting new work:

```powershell
git checkout main
git pull
git checkout -b feat/<short-name>
```

## Commands (PowerShell)

Run from the repo root. Quote the path because it contains a space.

```powershell
dotnet build .\BookTracker.slnx
dotnet run   --project .\BookTracker.Web
dotnet watch --project .\BookTracker.Web   # hot reload
```

The Vue front end (`bookcase-ui\`), its five gates, and the dev server (Vite on its own port, proxying `/api` and `/.auth` to Kestrel's `http://localhost:5030`, so run `dotnet watch` beside it):

```powershell
npm --prefix .\bookcase-ui ci
npm --prefix .\bookcase-ui run lint
npm --prefix .\bookcase-ui run typecheck
npm --prefix .\bookcase-ui test
npm --prefix .\bookcase-ui run build      # writes .\BookTracker.Web\wwwroot\app\
npm --prefix .\bookcase-ui run dev
```

The API's OpenAPI document is committed at `bookcase-ui\src\api\openapi.json`, and `ApiDocumentTests` fails when it no longer matches the endpoints. The typed client reads `bookcase-ui\src\api\schema.d.ts`, generated from it. After an API change, refresh both:

```powershell
dotnet test .\BookTracker.Tests -e UPDATE_OPENAPI=1 --filter FullyQualifiedName~ApiDocumentTests
npm --prefix .\bookcase-ui run api:types
```

EF Core migrations always need both `--project` (Data) and `--startup-project` (Web):

```powershell
dotnet ef migrations add <Name> --project .\BookTracker.Data --startup-project .\BookTracker.Web
dotnet ef database update       --project .\BookTracker.Data --startup-project .\BookTracker.Web
dotnet ef migrations remove     --project .\BookTracker.Data --startup-project .\BookTracker.Web
```

## Local dev environment

End-to-end setup (Docker Desktop containers for SQL Server + Azurite, mkcert for the local TLS cert that keeps Azurite on HTTPS, EF migration commands) lives in [`docs/LOCAL-DEV.md`](docs/LOCAL-DEV.md). Run through that once on a fresh machine; the daily workflow is `docker compose up -d` then `dotnet watch --project .\BookTracker.Web`.

## Mobile considerations

Two distinct mobile surfaces:

- **Bookcase as a PWA** — installable on mobile + desktop, runs in standalone display mode with the same Blazor Server backend. Mobile-responsive Razor pages; primary in-bookshop surface is `/bookshop` (IndexedDB cache + scan + author lookup tabs).
- **Bookshelf MAUI Android app** — native sibling for the same in-bookshop use case, but offline-capable. Pulls a slim JSON catalog snapshot from Bookcase, caches it in local SQLite. **Shell + 3 bottom tabs** (see `docs/BOOKSHELF-UI-REDESIGN.md`): **Find** (owned-library search + inline scanner + ISBN → result), **Wishlist** (sortable, grouped), **Gaps** (per-series progress + missing pills); sign-in + sync live in a status sheet off the Find tab's sync chip. The app is offline search/scan of what you *own*; the "do better when online" layer is a separate arc (TODO #54).

When planning new features, always clarify which surface(s) it touches: **Bookcase web only**, **Bookcase web + PWA mobile**, **Bookshelf only**, or **both apps**. The decision drives where the work lands (Razor + JS, MAUI XAML + cache, or DTO + both consumers). Key mobile workflows: in-bookshop ISBN scan, author/title lookup, series gaps (do I need #6 of Foundation while I'm here?).

**Building and installing Bookshelf.** `BookTracker.Mobile` is outside `BookTracker.slnx` on purpose (see the comment in the solution file), so the main CI job never compiles it; `.github/workflows/mobile-build.yml` does, as the required `mobile-build` check, whenever a PR touches `BookTracker.Mobile/`, `BookTracker.Mobile.Cache/`, `BookTracker.Shared/` or `Directory.Build.props`. Drew's own install path is `dotnet build -t:Run -f net11.0-android -c Release` over USB: a Release build carries no `android:debuggable`, and because the SDK signs it with the same debug keystore as a Debug build (see the signing comment in `BookTracker.Mobile.csproj`), it installs over the previous build and the AAD redirect hash is unchanged. For a review install without the laptop, run `.github/workflows/bookshelf-apk.yml` from the Actions tab on the branch in question and approve the run when GitHub asks (the job sits in the `bookshelf-apk` environment, which needs Drew's approval, holds the secrets below as environment secrets, and signs in to Azure as the upload-only identity, which can only write to the `bookshelf-builds` container): it builds a Release APK (not debuggable) and then, in a separate step that runs no project code, signs it with Drew's debug keystore (restored from the `BOOKSHELF_DEBUG_KEYSTORE_B64` secret only for that step, so the APK installs over the USB build and the AAD redirect hash still matches), with `AppConfig.cs` written from the environment secrets `BOOKSHELF_TENANT_ID`, `BOOKSHELF_MOBILE_CLIENT_ID` and `BOOKSHELF_API_SCOPE` (secrets rather than variables so a public Actions log never shows them; the compile check uses the example file's placeholders instead), uploads it to the private `bookshelf-builds` container on the covers storage account and names the blob in the job summary. It publishes no link and no artifact (the repo's Actions pages are public); Drew downloads the blob with his own Azure login from the portal. The orchestrator merges a Bookshelf change on review like any other, new pages, tabs and navigation included, and Drew checks what has merged at a test install of his choosing, from a running list in the backlog. Two kinds of change wait for his yes after review, with the PR labelled `needs-drew`: the cache schema or the sync format (they can lose or strand what is on the phone), and sign-in or token handling (they can lock him out).

## AI integration

Three AI providers supported in code, selectable at runtime via toggle on the AI Assistant and Bulk Add pages:

- **Anthropic** (direct public API) — Claude Sonnet for fast ops, Opus for deep analysis. Provisioned in prod when `-AnthropicApiKey` is supplied to `deploy.ps1`.
- **Microsoft Foundry** (Claude on Azure) — supported in code but **not currently provisioned**: the project's subscription type is one Microsoft excludes from Claude eligibility on Foundry. See `infra/README.md` and `TODO.md`.
- **Azure OpenAI** — GPT-4o. Provisioned automatically in `eastus2` (with a Private Endpoint and KV-stored key) by `infra/modules/ai-services.bicep`.

Config under `AI:` section in appsettings. Only providers with valid config are available; the picker auto-detects. In prod, secret values resolve via Key Vault references — see `infra/README.md` for the wiring. Every successful call records an `AiUsage` row (provider, model or deployment, operation, input and output tokens) through the `RecordAiUsage` command, and `/assistant` shows this month's calls, tokens and cost priced from `AI:Prices` (dollars per million tokens, keyed by model id or deployment name).

## Cover storage

Book cover images are mirrored from upstream providers (Open Library, Google Books, Trove) into Azure Blob Storage so renders never depend on upstream latency. `IBookCoverStorage` (`BookTracker.Web/Services/Covers/`) downloads the upstream URL (only an `https` URL whose host resolves to a public address, at most three redirects; only an allowed raster content type — JPEG, PNG, GIF, WebP — at most 10 MiB and within the client timeout; anything else is skipped with a logged warning and the row keeps its upstream URL), normalises via SkiaSharp (JPEG, max 1200px on the long edge; an allowed type that SkiaSharp cannot decode is skipped with a logged warning and the row keeps its upstream URL; same imaging library as the Bookshelf cover cache), uploads to the `book-covers` container, and the URL stored on `Edition.CoverUrl` / `Book.DefaultCoverArtUrl` swaps to the blob URL.

`CoverMirrorBackgroundService` polls every 30s for un-mirrored URLs and processes them in batches of 50. The same poll handles the backfill of upstream URLs already in the database and the mirroring of newly added covers; there is no save-site integration. Each unsuccessful attempt is recorded in a `CoverMirrorState` row: a transient failure (5xx, 408, 429, timeout, network or upload error) is retried on a backoff doubling from 1 minute to 24 hours, a permanent refusal is skipped until the row's URL changes, and state rows whose Edition or Book is gone are swept every tick.

Local: Azurite emulator on `localhost:10000` (see Docker Compose section above). Connection string + endpoint URL are in `appsettings.Development.Example.json` using Azurite's well-known dev account name. Prod: real Storage Account provisioned by `infra/modules/cover-storage.bicep`. The blob client has two configuration shapes, chosen by `CoverStorageOptions.AuthMode` in `CoverBlobServiceClientFactory`: `CoverStorage:ConnectionString` (account key; in Azure it lives in Key Vault as `CoverStorageConnectionString` and resolves via a KV reference), or `CoverStorage:ServiceUri` (the account's blob endpoint, `https://<account>.blob.core.windows.net/`) used with `DefaultAzureCredential`, which in App Service is the slot's managed identity holding Storage Blob Data Contributor on its own container. The connection string wins when both are set; cover storage is enabled when either is. `app-config.bicep` sets both, slot-sticky, from the cover-storage module; local Azurite uses the connection string and leaves `ServiceUri` empty.

## Tests

Two xUnit projects:

- **`BookTracker.Tests\`** — Bookcase tests. xUnit + NSubstitute against a **real SQL Server via MSSQL Testcontainer** (one container per process, Respawn-based wipe + reseed per `TestDbContextFactory`). Playwright E2E lives in `E2E/` (gated by `Category=E2E`) — requires `ms-playwright` browsers locally.
- **`BookTracker.Mobile.Cache.Tests\`** — Bookshelf cache tests. Pure xUnit + real SQLite files (GUID-named temp files, one per test). No MAUI runtime needed.

CI runs `dotnet test` on all PRs to main. The full suite must stay green before merge. The Integration category needs Docker for Testcontainers, so a headless orchestrator run (above) covers Unit and Component locally and relies on the CI job for Integration; the gate report on its PRs says so.

## Blog

Posts in `blog/` follow the shared syndication contract: [`drew-blog/docs/BLOG_POST_CONTRACT.md`](https://github.com/N3rdage/drew-blog/blob/main/docs/BLOG_POST_CONTRACT.md) (maintained there — link it, don't copy it). They syndicate to `silly.ninja` under `/library/{slug}/`, and the aggregator's sync **validates and decorates — it never repairs**, so a non-compliant post fails the sync loudly. Load-bearing rules:

- **Filenames + slugs are frozen after publish** — `YYYY-MM-DD-NN-slug.md`; site URLs and inbound cross-links hang off them. Never rename a post or change a slug.
- **Frontmatter requires** `title`, `description`, `date`, `author`, `reviewed_by`, `slug`, `tags`. `date` == filename date; `slug` == filename remainder after `YYYY-MM-DD-NN-`; `tags` is a flat lowercase list. `description` is 1–2 plain-text sentences (no markdown) feeding listings, RSS, and OG cards.
- **No H1 in the body** — the site layout renders the frontmatter title; body headings start at `##`.
- **Sibling-post links are relative** — `[text](./YYYY-MM-DD-NN-slug.md)`, so they work on GitHub *and* get rewritten to `/library/{slug}/` by the sync. Links to non-post targets (repo root, code files, external sites, the `blog/` directory itself) stay absolute.
- **Images** are relative (`./images/…` or `images/…`) with alt text; the sync copies them.

`blog/sources/` (retros, backlogs, raw material) is ignored by the sync — it's mining input for posts, not published content. A push to `main` touching `blog/**` fires `.github/workflows/notify-drew-blog.yml`, which pings drew-blog to re-sync (no-ops safely until the `DREW_BLOG_DISPATCH_TOKEN` secret exists).

## Session memory

Durable cross-session memory — feedback rules, arc retros, runbooks, project context — lives in the git-tracked **`.claude-memory\`** directory, indexed by `.claude-memory\MEMORY.md`. Claude Code's auto-memory loads that index at the start of every session and reads individual topic files on demand.

**Do NOT add an `@.claude-memory/MEMORY.md` import (or any `@` import of the index) to this file.** Auto-memory already loads the index every session via the symlink below, so an import double-loads the ~16 KB file. The import *looks* missing only because the symlink does its work invisibly. Background: `retros/retro_config_memory_cleanup.md`.

The load works because auto-memory's per-project directory (`~\.claude\projects\<repo-slug>\memory`) is a symlink to the in-repo `.claude-memory\`. On a fresh machine, recreate that link once with `scripts\link-claude-memory.ps1`; without it, auto-memory reads/writes a machine-local directory and the committed memory neither loads nor captures new notes into the repo.
