# Architecture

This document describes the overall design and structure of BookTracker. It should be kept up to date as the system evolves.

## Overview

BookTracker is the codebase / namespace umbrella for **two apps**:

- **Bookcase** — the ASP.NET Core Blazor Web App (Interactive Server) backed by EF Core + Azure SQL. Catalog, edit, browse, AI assistant, bookshop-mode scanning. PWA-installable on mobile and desktop. Deployed at `books.silly.ninja`.
- **Bookshelf** — the .NET MAUI Android companion. Offline-capable in-bookshop tool. Consumes a slim JSON catalog snapshot from Bookcase; doesn't talk to SQL directly.

AI features sit in Bookcase via multiple providers: Anthropic (Claude, public API) and Azure OpenAI (GPT-4o, Azure-hosted). Microsoft Foundry (Claude on Azure) is supported in code but not currently provisioned — see `infra/README.md` and `TODO.md`.

Target deployment for Bookcase: Azure App Service + Azure SQL (Standard S0) via GitHub Actions. SQL, Key Vault, and Azure OpenAI sit behind Private Endpoints; the cover-storage account is public (its cover containers allow anonymous blob reads); the App Service reaches them through VNet integration + a peered eastus2 VNet for the OpenAI account. Bookshelf is an APK that talks to Bookcase's `/api/*` surface over HTTPS with AAD bearer tokens.

## Solution structure

```
BookTracker.slnx
  BookTracker.Data/                Class library — entities, DbContext, EF migrations
  BookTracker.Application/         Command + query handlers, the IDispatcher, read-model
                                   projections + formatters — the DDD/CQRS spine
  BookTracker.Shared/              Wire-format DTOs (CatalogSnapshot, BookSnapshot, …)
                                   — no EF dependency, referenced by Web + Mobile
  BookTracker.Web/                 Blazor Web App (Bookcase) — UI, ViewModels (dispatch-only), /api/*
  BookTracker.Mobile.Cache/        SQLite-backed catalog cache library — pure net10.0
                                   (referenced by Mobile + tested independently)
  BookTracker.Mobile.Cache.Tests/  xUnit tests for the cache, no MAUI runtime needed
  BookTracker.Tests/               xUnit tests for Web — real SQL via Testcontainers
  BookTracker.Tools.SnapshotDump/  Console tool that dumps the catalog to a JSON snapshot

Outside the solution:
  BookTracker.Mobile/              .NET MAUI Android app (Bookshelf) — net10.0-android;
                                   built by its own project file and the mobile-build workflow
```

All projects target `net10.0` except `BookTracker.Mobile`, which targets `net10.0-android`.

## Data model

```
Book                                                ← physical-object grouping
  Title, Category (Fiction/NonFiction),
  Status (Unread/Reading/Read/Reference), Rating (0-5),
  Notes, DateAdded, DefaultCoverArtUrl, Synopsis + SynopsisSource,
  UpdatedAt (DATETIME2, default GETUTCDATE(), indexed),
  DeletedAt (nullable, filtered index, soft-delete tombstone)
  ├── Series (many-to-1, optional) + SeriesOrder (int sort key)
  │     + SeriesOrderDisplay (optional label, e.g. "4.5" interquel)
  │           ← the book is installment N of a publication series
  ├── Works (many-to-many via BookWork join)         ← what's actually inside the book
  │     BookWork.Order = per-book display position (0-based, appends on add,
  │       user-reorderable); works render in this order, not alphabetically
  │     Title, Subtitle, FirstPublishedDate, Synopsis + SynopsisSource
  │     ├── WorkAuthors (many-to-many → Author via WorkAuthor join;
  │     │     Role = Author/Editor/Translator/…, Order = display position per role)
  │     └── Genres (many-to-many → Genre)
  ├── Editions (1-to-many)
  │     ISBN (filtered unique, nullable for pre-ISBN books),
  │     Format, EditionNumber (nullable — "3rd ed."),
  │     DatePrinted, CoverUrl
  │     ├── Copies (1-to-many)
  │     │     Condition (AsNew..Poor), DateAcquired, Notes
  │     └── Publisher (many-to-1, optional)
  └── Tags (many-to-many, e.g. "follow-up")

Series
  Name (unique), Author (string, optional, display-only),
  Type (Series/Collection),
  ExpectedCount (for numbered series), Description
  └── Books (1-to-many)

Author
  Name (unique)
  CanonicalAuthorId (nullable self-FK — pen name aliases)
  └── Aliases (1-to-many — inverse of CanonicalAuthorId)
  └── Works (many-to-many via WorkAuthor)

Genre
  Name (unique), ParentGenre (self-referential)
  └── Children (1-to-many)
  └── Works (many-to-many)

Publisher
  Name (unique)
  └── Editions (1-to-many)

Tag
  Name (unique)
  └── Books (many-to-many)

WishlistItem
  Title, Author, Priority (Low/Medium/High), Price,
  ISBN (optional), Series (optional FK), SeriesOrder

IgnoredDuplicate
  EntityType (Author/Work/Book/Edition), LowerId, HigherId,
  DismissedAt, Note — records user-dismissed duplicate pairs for /duplicates.
  Polymorphic across four entity types (no FK); orphaned rows swept on detect.

TidyRun
  Kind, StartedAt, FinishedAt, DollarLimit, BookLimit, BooksExamined,
  SpentUsd, State (Running/Finished/Stopped/Failed), StopReason
  — one AI tidy-up pass; bookkeeping outside every aggregate.
  └── TidyProposal (1-to-many via RunId, restrict on delete)
        Kind, SubjectKey, SubjectLabel, CurrentValue, ProposedValue,
        Payload (JSON), Reason, Confidence (0-100),
        State (Waiting/Accepted/Rejected), CreatedAt, DecidedAt,
        Fingerprint (unique per Kind; one waiting proposal per Kind + SubjectKey)
  └── TidyRunExaminedBook (1-to-many via TidyRunId, cascade on delete)
        TidyRunId + BookId (composite key; no FK to Book)
        — the books the run has examined, which a resumed run skips

CoverImageHash
  EditionId (key; no FK to Edition), Url, Sha256
  — the cover tidy-up's hash of an edition's downloaded cover, for the
    same-image check; bookkeeping outside every aggregate, swept on a run start.

GenreSeed (BookTracker.Data/Migrations/Seeds/GenreSeed.cs)
  The genre list the 2026-04-14 migration inserts into a fresh database;
  frozen, used only by that migration. The database owns the genre list.
```

Key design decisions:
- **Work vs Book vs Edition vs Copy**: A `Work` is the abstract creative unit (a story / novel / play / poem). A `Book` is the physical-object grouping containing one or more Works (a compendium contains many; a novel contains one). An `Edition` is a specific printing of the Book with a unique ISBN. A `Copy` is the physical item you own. Authorship, subtitle, and genres belong to the Work, not the Book — a Christie short-story collection is "horror" because each contained story is, not because the volume itself is tagged. Series membership belongs to the **Book** — the book is installment N of a publication series (see Series.Type below).
- **Author entity with self-referential pen names**: each `Work` credits one or more specific `Author` rows through `WorkAuthor` join rows (with a `Role` and a per-role `Order`; `Order` 0 is the lead). Pen names (Richard Bachman) get their own Author row with `CanonicalAuthorId` pointing at the canonical (Stephen King). A Bachman novel is *displayed* as "by Richard Bachman" (its `WorkAuthor` row points at Bachman) but aggregations group by `CanonicalAuthorId ?? Id` so King's tally includes the Bachman titles. Lookups are find-or-created **eagerly at the picker** (typing a fresh name and committing it — chip Enter/comma, dropdown-pick, or field blur — creates the row immediately), with find-or-create on save kept as a net for ISBN-prefilled names that bypass the picker. Merging duplicates and managing aliases happens on `/authors`.
- **Single-Work books are the common case** — the Add page auto-creates one Work alongside the Book and mirrors the title between them. Compendium support (multiple Works per Book) lives on Book Detail's "Add Work" dialog. After the Add book page saves a book, `ResolveWishlistHit` removes the wishlist item whose ISBN (exact, normalised to digits and X) equals the edition's, or removes none and says so when several match.
- **Edition.ISBN is unique** (filtered — pre-1974 books with no ISBN coexist as nullable rows).
- **Series.Type**: `Series` = numbered with known order; `Collection` = loose grouping. Series membership is **per-Book** — the book is installment N of a publication series. A single-Work novel and a multi-Work short-story collection both sit in the series as one installment; the constituent Works carry no series of their own.
- **Genre hierarchy**: top-level genres with sub-genres. Selecting a sub-genre auto-selects its parent. The `/genres` page reads the list through `GetGenreList` and edits it through `AddGenre`, `RenameGenre`, `MergeGenre` and `DeleteGenre` (`Application/Genres/`): a name is trimmed, required, at most 100 characters and unique ignoring case; `Genre.MoveUnder` and `Genre.MergeInto` refuse anything that would put a genre inside itself or its own descendant; a merge moves every work on the source to the target through `Work.SetGenres` (never linking it twice, so those books' `UpdatedAt` bumps) and the source's sub-genres under the target, then deletes the source; a delete is refused while any work or sub-genre uses the genre. A rename bumps no book, since the catalogue snapshot carries no genres.
- **Loans live on the Copy**: a `Loan` (free-text `BorrowerName`, `LentOn`, optional `DueOn`, `ReturnedOn` null while open) belongs to the Book aggregate through `Copy.Loans`; `Copy.LendTo` / `Copy.MarkReturned` are the only write paths, a copy has at most one open loan (entity check plus a filtered unique index on `CopyId WHERE ReturnedOn IS NULL`), returned loans stay as history, and `Book.SoftDelete()` refuses while any copy is lent out.
- **A copy can leave the collection without being deleted**: `Copy.Disposition` (`CopyDisposition`: `Owned` by default, `Donated`, `Lost`, `Damaged`, `Sold`, stored as int) with `RemovedOn` and an optional `RemovalNote`, written only through `Copy.RemoveFromCollection` (refused while the copy is lent out) and `Copy.RestoreToCollection`; the row and its loan history stay, and a removed copy cannot be lent.
- **A copy can carry a short label** (`Copy.Label`, at most 50 characters, trimmed, blank stored as null; "signed", "reading copy") to tell copies of the same book apart, written through `Edition.AddCopy` and `Copy.UpdateDetails`. It shows beside the copy on Book Detail, in the lend dialog and on `/loans`; it is Bookcase-only and stays out of the catalog snapshot.
- **Book.UpdatedAt** is auto-stamped on aggregate change via `BookUpdatedAtInterceptor` (a `SaveChangesInterceptor`) — any change to the Book itself OR to its Edition / Copy / Loan / Work / WorkAuthor / Tag membership bumps the Book row's timestamp. Backs the delta-sync `?since=` filter on `/api/catalog-snapshot`. Save sites don't need to set it explicitly. A value converter pins `Kind=Utc` on read so cross-timezone clients round-trip the watermark correctly.
- **Book.DeletedAt** drives a soft-delete shape: a global EF `HasQueryFilter(b => b.DeletedAt == null)` hides tombstoned rows from every normal query (Library / View / search / merge). The husk row survives only so the catalog snapshot can emit it in `deletedIds[]` for Bookshelf clients to drop locally. Aggregate children (Editions + Copies + joins) are hard-removed at delete time — the husk has no aggregate. `Book.SoftDelete()` is the one write path; `DeleteBookHandler` and `MergeBooksHandler` (loser-side) are its two callers.

## Architecture pattern — MVVM over a CQRS spine

The app follows MVVM at the UI edge, with all data access behind a thin DDD/CQRS
application layer (see [Application layer](#application-layer--cqrs-spine)):

```
[Razor Component (.razor)]  ←→  [ViewModel (.cs)]  ──IDispatcher──▶  [Command / Query handlers]
     View (UI binding)           State + UI logic                    (BookTracker.Application)
                                (no DbContext)                                │
                                                                    ┌─────────┴─────────┐
                                                              [Rich aggregates]   [Read projections]
                                                              (BookTracker.Data)   (AsNoTracking → DTO)
```

- **ViewModels** are plain C# classes under `BookTracker.Web/ViewModels/`. They hold UI state + presentation logic and **dispatch commands/queries** — they never touch `DbContext`; every read and write goes through `IDispatcher`.
- **Razor components** are thin views that inject a VM and bind to its properties. UI concerns only: JS interop, navigation, Blazor lifecycle.
- **Services** handle external concerns: ISBN lookup (Open Library / Google Books / Trove), the LLM calls behind the AI features, and cover storage. A service that needs library facts dispatches a query through `IDispatcher`, as a ViewModel does. The exceptions are the two background services `CoverMirrorBackgroundService` (with its `CoverMirrorQueue` helper) and `EditionFormatBackfillService`, which read and write the database through `IDbContextFactory<BookTrackerDbContext>` themselves (see [Application layer](#application-layer--cqrs-spine)). Merges are commands (see below). `MarkdownDocumentService` serves the user guide and style guide to `/manual` and `/style`: a fixed allow-list of names maps to `docs/*.md` files that the Web project ships beside its binaries, it renders them with Markdig (raw HTML disabled, pipe tables and heading anchors on, links limited to relative, http(s) and mailto, anything else rewritten to `#`), and it caches each rendered document and its `##` contents list for the life of the process.

How a failure reaches the user: every ViewModel that takes `IDispatcher` derives from `DispatchingViewModel` (`DispatchingViewModelLayeringTests` enforces it) and routes each dispatch through its `DispatchAsync`. A `DomainRuleException` or `NotFoundException` is an expected outcome, so `DispatchAsync` clears `Error` at the start of each attempt, catches those two, sets `Error` to the message the domain wrote and returns false (or the default result); the component renders `Error` through the shared `ActionError` alert where the user acted: directly above the action buttons in a dialog or form, near the main actions on a page with actions in several places. The dialog stays open with the input intact. Snackbars are for successes only. Any other exception is a fault and propagates to `PageErrorBoundary`, the single `ErrorBoundary` around the page body and `MudDialogProvider` in `MainLayout.razor`: it logs the exception with a trace id, shows the `ErrorMessageMapper` title and body with that id and a Recover button, and keeps the circuit alive. Navigating to another page recovers it. `/Error` remains for failures outside a circuit.

VM lifetime:
- **Transient**: most VMs — each component instance gets its own.
- **Scoped**: `AIAssistantViewModel` and `IAIAssistantService` — shared across the Blazor circuit so the call counter and prompt cache persist per session.

## Application layer — CQRS spine

`BookTracker.Application` is the seam between the UI and the data. It owns all write **and**
read logic: no ViewModel, page or component touches `DbContext`. Five files in `BookTracker.Web`
are the named exceptions (C1): `ProgramSetup.cs` (the composition root, which registers the
context factory and runs the Development-only migrate-on-startup), `Api/WarmupEndpoints.cs` (the
`/warmup` probe), `Services/Covers/CoverMirrorBackgroundService.cs` with its helper
`Services/Covers/CoverMirrorQueue.cs`, and `Services/EditionFormatBackfillService.cs`. The
compiler does not enforce the rule: `BookTracker.Web` references `BookTracker.Data`, so a new
injection of `IDbContextFactory<BookTrackerDbContext>` in Web compiles.
Design + binding conventions (C1–C12) live in `docs/BACKEND-REFACTOR-DESIGN.md`.
`BookTracker.Tests/Architecture/WebLayeringTests.cs` enforces the seam: no type in `BookTracker.Web` takes or holds a `BookTrackerDbContext`, its factory or a `DbSet<>` except the five exceptions (`ProgramSetup`, `WarmupEndpoints`, `CoverMirrorBackgroundService`, `CoverMirrorQueue`, `EditionFormatBackfillService`), and no ViewModel or component holds a Data entity (Data enums are allowed).

`BookTracker.Tests/Architecture/AccessibleNamesTests.cs` fails on a `MudIconButton` or `MudToggleIconButton` without an `aria-label` (a `title` does not count) and on an `img` or `MudImage` without `alt` (`alt=""` is fine for a decorative cover) in any `.razor` file under `BookTracker.Web/Components/`.

- **Dispatcher.** A thin hand-rolled `IDispatcher` (`Send(ICommand)` / `Query(IQuery<T>)`) — **no MediatR**. Handlers are discovered by a convention scan (`AddApplicationLayer()`) over the assembly, so a new handler is registered the moment it exists (and the integration tests, which dispatch through the same scan, pick it up too).
- **Commands** name **atomic user gestures, not table columns** (C10): `MarkBookRead(rating, notes)` is one command, not `SetStatus` + `RateBook` + `UpdateNotes` — one load, one save, one `UpdatedAt` bump. Handlers load the aggregate, call a method on it, and save; invariants live **on the entity** (e.g. `Book.Rate` enforces 0–5, `Work` self-orphans at ref-count 0 — C11). `Book`'s scalar fields are written only through its methods — the setters are private (`UpdatedAt` / `DeletedAt` internal, for the interceptor and `SoftDelete`) and the compiler enforces it; its collections (`Editions`, `Tags`, `Works`, `BookWorks`) are read-only over private backing fields, written only through its methods (`AddEdition` / `RemoveCopy` / `MoveEditionsTo`, `AddTag` / `RemoveTag` / `AdoptTagsFrom`, `AttachWork`, `SoftDelete`). Every entity collection follows that shape (C7): `IReadOnlyCollection<>` over a field EF maps with `UsePropertyAccessMode(Field)`, and `BookTracker.Tests/Architecture/EntityCollectionTests.cs` fails on a `List<>` / `ICollection<>` or a public collection setter. `Edition`'s and `Copy`'s scalar fields (and their foreign keys) are likewise written only through their methods (`Edition.UpdateDetails` / `SetCover` / `ReplaceCoverUrl` / `ChangeFormat` / `ReassignPublisher` / `MoveToBook` / `FillBlanksFrom` / `AdoptCopiesFrom` / `AddCopy`, `Copy.UpdateDetails` / `LendTo` / `MarkReturned` / `RemoveFromCollection` / `RestoreToCollection`): the setters are private and the compiler enforces it; both are created only through `book.AddEdition` / `edition.AddCopy` (internal constructors, which the tests' `TestEditions` builder also reaches). `Work`'s scalar fields and `WorkAuthor` rows are written only through `Work`'s methods (`WorkAuthor.Order` and `Role` only through `Work.AssignAuthorship`), and the compiler enforces it; `Work`'s collections are read-only over private backing fields, written only through its methods (`MergeWorks` calls `AdoptGenresFrom` and `LeaveAllBooks`; `Book.AttachWork` adds the link through the internal `AddBookWork`). `Series`' fields are written only through `Series.Create` / `UpdateDetails` and `WishlistItem`'s only through `WishlistItem.Create` / `CreateSeriesSlot` / `SetIsbns`, and the compiler enforces it; series name uniqueness stays in the handlers (`SeriesNameGuard`). Merge operations are transactional commands (`MergeBooks`/`MergeWorks`/`MergeAuthors`/`MergeEditions`/`MergePublishers`): one explicit transaction around a single save, and every write goes through an entity method (see the per-merge sections below).
- **Queries** are read-only `AsNoTracking()` SQL **projections to custom read-model records** (C5), not `Include` graphs — the heavy lifting stays in SQL and only the displayed scalars cross the wire (see [[feedback_light_reads_custom_projections]]). Each display VM has a matching `Get*` query handler under `Application/<Feature>/`.
- **Shared read-models.** Counts/cover-picks that several readers need have one owner: `AuthorRollups` (per-author distinct work/book/series counts via correlated `COUNT(DISTINCT)` subqueries; canonical totals sum the alias members) backs `/authors`, the catalog snapshot, and Home's top-authors; `GenreReads.TopGenresAsync` backs Home + the AI prompt; `BookCovers.PickAsync` is the single-Work-cover-else-any pick shared by the merge previews. Pure display formatters (`WorkAuthorshipFormatter`, `SeriesOrderParser`, `PartialDateParser`, `BookFormatExtensions`) live in `Application/Formatting/` so a read handler can project a formatted field on the same side of the boundary as its DTO.
- **Testing shape.** DB-backed assertions are integration tests under `BookTracker.Tests/Application/<Feature>/*HandlerTests` (real SQL via Testcontainers, dispatched through `AddApplicationLayer()`); VMs keep thin `IDispatcher`-mock unit tests over the presentation logic that lives in the VM.

## DbContext lifetime

Blazor Server circuits are long-lived while `DbContext` is scoped and not thread-safe. The app uses `IDbContextFactory<BookTrackerDbContext>`:

```csharp
await using var db = await dbFactory.CreateDbContextAsync();
```

A short-lived context is created per operation. Never inject `DbContext` directly.

## Pages and routes

| Route | Page | Purpose |
|-------|------|---------|
| `/` | Home | Dashboard — book count, author/genre stats, and a "Due back" panel (`GetDueBack`) shown while anything is lent out: up to 10 loans with a return date, soonest first, each linking to its book with "title · borrower · due date", an "Overdue" chip from the day after the due date (`LoanDates`), and an "Add to calendar" `.ics` link; a count of loans with no return date; "See all" goes to `/loans`. |
| `/books` | Library | Filterable book list (search, category, genre, tag, author, **status**, **series**). Group-by picker (Author / Genre / None); a grouped view renders each group as a row that drills into a flat, filtered book list. **Series browsing is the Series filter + reading-order sort, not a grouping mode.** Filters reduce within groups. Desktop table + mobile cards. **Inline status/rating quick-set:** each row's status chip is a menu and its stars are editable (without opening the book) — picking **Read** opens `MarkReadDialog` to capture rating + notes in one step; other statuses persist immediately. Edited rows are patched in place (not re-queried) so a book moved out of the active status filter stays visible until the next explicit reload. The status filter doubles as a re-triage worklist. A book with a copy out on loan shows a "Lent to {borrower}" chip on its row and card (`BookListItem.LentTo`); it is a marker only and filters nothing. |
| `/books/add` | Add Book | ISBN lookup + manual entry. Creates Book + Edition + Copy. Series suggestion after lookup **plus a manual series typeahead** (pick existing or create new + order). Collection mode for multi-Work compendiums with inline existing-Work attach via title typeahead. |
| `/books/{id}` | Book Detail | Default browsing surface for a single book. Read-only scaffold with inline auto-save (rating / status / notes / tags) plus a Delete affordance. Modal edits open `BookEditDialog` / `WorkEditDialog` / `EditionFormDialog` / `CopyFormDialog` / `AddWorkDialog` / `ContentsDialog` (a pasted table of contents parsed by `ContentsParser` into new Works via `AddContentsToBook`). Each copy can be lent (`LendDialog`, which lends several copies to one borrower in one go) and marked returned from here. Every edit surface is reachable from here; there is no separate edit page. |
| `/books/bulk-add` | Bulk Add | Rapid ISBN entry (text or barcode scanner). Discovery grid with async lookup, accept/follow-up, duplicate detection. An opt-in "Ask AI for genres" switch (off by default, per circuit) asks the active provider for genres during a row's lookup when the rule-based match over the lookup's subject strings finds nothing or only top-level genres; the row lists its genres before Accept with AI-sourced names marked "AI". |
| `/bookshop` | Bookshop Mode (PWA) | Mobile-optimised offline-capable surface for the "in a real bookshop" use case. ISBN scan + manual ISBN + author lookup tabs, backed by an IndexedDB cache populated from `/api/catalog-snapshot`. Sibling of Bookshelf MAUI — separate cache, same DTO shape. |
| `/series` | Series List | All series/collections with completion status |
| `/series/new` | New Series | Create a new series or collection |
| `/series/{id}` | Edit Series | Edit series, manage books in series, reorder |
| `/shelf-order` | Shelf order | Read-only list for shelving at the bookcase, readable on a phone and printable: books grouped by the top-level genre of their first Work (the alphabetically first root when there are several, others shown as "also"; no genre → a last "Unsorted" group), each group ordered by lead-author surname, series and series order, year first published, then title (`GetShelfOrder`, `ShelfOrderKey` in `Application/Shelf/`). |
| `/wishlist` (also `/shopping`) | Wishlist | Search-and-add card (ISBN or title/author lookup through Open Library / Google Books / Trove), series gaps, open-ended series, and the wishlist itself. `/shopping` is a second route on the same page. |
| `/loans` | On loan | Copies currently lent out (`GetOpenLoans`), grouped by borrower with a count per borrower; each row shows cover, title (links to the book), author, lend date, due date or "no return date", and an "Overdue" chip from the day after the due date (`LoanDates`, owner's time zone). "Returned" closes the loan as of today (`ReturnLoan`) and drops the row in place. A loan with a due date has an "Add to calendar" `.ics` link, and a borrower with at least one has "Add all to calendar". A collapsed History panel loads the returned loans on first expand (`GetLoanHistory`, newest return first, at most 200). Card rows at every width, so it reads on a phone. |
| `/assistant` | AI Assistant | Book advisor (Opus), genre cleanup, collection cataloguing, shopping suggestions (Sonnet). |
| `/tidy` | Tidy-up | A start-a-run panel: the kinds that have a strategy (or a line saying none is available), a dollar limit and a book limit (the kind's last run's limits, or $1.00 and a pilot of 50 books for a kind never run), and Start (`StartTidyRun`), disabled while a run is running. Below it the run history (`GetTidyRuns`): kind, state, books examined of the limit, spend of the limit and stop reason, with Stop (`StopTidyRun`) on a running run; the page re-reads the runs every 3 seconds while one is running and reloads the proposals when it ends. Then the AI tidy-up proposals (`GetTidyProposals`), filtered by kind (default all) and state (default Waiting). Each row shows the subject, the current and proposed values side by side, the reason and the confidence as a percentage, with Accept (`AcceptTidyProposal`) and Reject (`RejectTidyProposal`). "Accept all shown", disabled while any single decision is in flight, confirms with the count, then dispatches `AcceptTidyProposals` with the waiting ids shown. A decision that fails shows its reason on that row and the row stays waiting; any other decision reloads the list. An applier that throws is logged and the row shows a plain message, never the exception text. `TidyViewModel` only dispatches. |
| `/manual` | User manual | `docs/USER-GUIDE.md` rendered through Markdig, with a contents list linking to its `##` headings. |
| `/help` | Help | Static page listing every nav page with a one-line description and a `manual#<section>` link, plus the key concepts. No service or data access. |
| `/style` | Style guide | `docs/STYLE-GUIDE.md` rendered the same way as `/manual`. |
| `/authors` | Authors | MudBlazor list with per-row drill-down to Works/Books, alias rollup on canonical rows, inline rename / merge / alias-resolve. Deep-linked from Home top-10. |
| `/authors/{id}` | Author Detail | Per-author drill-down — works list, alias graph, attached books. |
| `/publishers` | Publishers | MudBlazor list mirroring `/authors` structurally — per-row drill-down to editions, inline rename, two-step-confirm merge (no alias model — outright absorption), delete-unused. |
| `/genres` | Genres | The genre tree (`GetGenreList`, a flat read the view model nests) with each genre's work count; add at the top level or under a parent, inline rename, two-step-confirm merge that says how many works and sub-genres move (the genre and its descendants are not offered as targets), delete offered only at zero works and zero sub-genres. |
| `/privacy` | Privacy | The project template's placeholder page; it holds no policy text. |
| `/duplicates` | Duplicates | Tabs for Authors / Works / Books / Editions. Lists candidate duplicate pairs detected on-demand. Dismiss false positives (reversible via the "Dismissed" section). Author, work and edition pairs have a Merge → button. A book pair shows each side's editions (format, publisher, date, edition number, ISBN, owned copy labels) and offers four outcomes, each with a one-line description, a survivor choice where it applies, and Confirm / Cancel: captured twice (`DeleteBook` on the other), same book with two copies (`MergeBooks`, then `MergeEditions` per same-printing match), different editions (`MergeBooks`, then a dismissal per edition pair the report would flag), and not the same book (dismiss). `DuplicatesViewModel` composes the dispatches and `BookPairPlan` decides which editions merge or are dismissed. Web-primary, desktop-first layout. |
| `/duplicates/merge/author/{idA}/{idB}` | Merge authors | Side-by-side review of the pair, radio to pick a winner, preview of impact (N works + M aliases to reassign), transactional merge. Refuses when the two authors resolve to different canonicals — user resolves aliases on `/authors` first. |
| `/duplicates/merge/work/{idA}/{idB}` | Merge works | Side-by-side review, radio to pick a winner, preview of impact (books to reassign + any books that already contain both → loser dropped). Transactional with auto-fill-empties semantics. Refuses if the two resolve to different authors (merge authors first). |
| `/duplicates/merge/edition/{idA}/{idB}` | Merge editions | Side-by-side review with cover thumbnails, winner radio, preview of copies to reassign + which empty winner fields will be auto-filled from loser (ISBN, date printed, publisher, cover). Refuses cross-book edition merges (merge the Books first). |

## API endpoints (Minimal API)

Lightweight JSON surface consumed by Bookshelf (MAUI) and `/bookshop` (PWA). Each domain gets its own `*Endpoints.cs` static class with an extension method on `IEndpointRouteBuilder`; `ProgramSetup.cs` maps them all together. All routes (except `/warmup`) are gated by Easy Auth at the App Service platform layer — there's no app-side auth middleware.

| Route | Purpose |
|-------|---------|
| `GET /api/catalog-snapshot[?since=<ISO 8601 UTC>]` | Slim catalog JSON. Full snapshot when `since` is absent; delta of changed Books + `deletedIds[]` when present (soft-deleted Books, and Books removed from the collection, since the token). Only in-collection Books (`CollectionMembership`) are listed, and author counts use the same rule. Returns Authors + Series in full regardless of `since` (they're tiny + the rename-propagation case is brittle on a filtered list). The response carries a `LatestUpdatedAt` watermark the client stores and sends back as the next `?since=`. Drives Bookshelf catalog refresh + `/bookshop` cache hydration. |
| `GET /api/wishlist-snapshot` | Read-only wishlist projection for the `/bookshop` "shopping list" tab. Bookcase web remains the canonical writer (add/remove/edit). |
| `GET /api/online/isbn/{isbn}` | Resolves an ISBN the phone does not own against the provider chain (Open Library, then Google Books, then Trove; keys stay server-side) and returns an `OnlineIsbnLookup`. `Owned` names the library Book holding that exact edition (`SameEdition = true`) or, failing that, a live Book holding the same Work by normalised title and lead-author surname (`SameEdition = false`); null when the library owns neither. `WorkKey` is Open Library's work key from its `jscmd=details` record (null when another provider answered), for the phone to pass to `work-editions`. `400` when the cleaned ISBN is not 10 or 13 characters, `404` when no provider knows it. Consumed by Bookshelf's online layer. The three `/api/online/*` routes share one fixed-window limit of 60 requests a minute and answer `429` beyond it. |
| `GET /api/online/author-works?author=<name>` | An author's bibliography from Open Library (the only provider for this call; up to 100 works, most editions first) as `OnlineAuthorWorks`. Each `OnlineAuthorWork`'s `OwnedBookId` is the lowest-Id live Book holding a Work of the same normalised title whose lead author has the same normalised name, pen names rolled up both ways through `CanonicalAuthorId`; null when not owned. `400` when the name is blank; a provider failure is an empty `Works`. Consumed by Bookshelf's online layer ("Missing only"). |
| `GET /api/online/work-editions?workKey=<key>` | The editions of an Open Library work (the only provider for this call; up to 50) as `OnlineWorkEditions`. Each `OnlineEdition` carries the first ISBN-13 else ISBN-10 (cleaned), title, publisher, Open Library's publish date and physical format as given, and a cover URL (by cover id, else by ISBN); an edition without an ISBN is listed only when it has both a title and a publisher. `OwnedBookId` is the live Book holding an Edition with that exact ISBN (`FindOwnedEditions`); null when not owned. `400` when the key is not of the form `/works/OL…W`; a provider failure is an empty `Editions`. Consumed by Bookshelf's online layer (other editions of a work). |
| `GET /api/loans/{loanId}/calendar.ics` | An RFC 5545 calendar (`LoanCalendar`) holding one all-day event on the open loan's due date, titled `Return "{title}" to {borrower}`, with a display alarm at 09:00 that day. The UID is `loan-{id}@{host}` (the request's host, else `books.silly.ninja`), so adding it again updates the event. Served as `text/calendar` with `Content-Disposition: attachment; filename="loan-{id}.ics"`. `404` for an unknown or returned loan or one without a due date. Nothing is stored or sent; the "Add to calendar" links on Home and `/loans` point here. |
| `GET /api/loans/calendar.ics?borrower=<name>` | The same calendar with one event per open, dated loan to that borrower (`GetLoanCalendar`), as `loans-{borrower-slug}.ics`. `404` for a blank name or a borrower with no dated open loan. Linked from each borrower group on `/loans`. |
| `GET /warmup` | Anonymous slot-swap warmup probe — wired via `WEBSITE_SWAP_WARMUP_PING_PATH` in Bicep. Does a trivial `Books.Take(1)` to warm the SQL connection pool + managed-identity AAD token before the slot promotes. One of the two paths excluded from Easy Auth (alongside PWA static assets). |

## Shared components

| Component | Purpose |
|-----------|---------|
| `BookForm.razor` | Book metadata fields (title, author, category, status, rating, notes, cover URL) + cover preview |
| `MudGenrePicker.razor` | Genre chips plus a type-to-search autocomplete (picking a sub-genre includes its parent); fuzzy-matches ISBN-lookup subjects against the genre list on request |
| `EditionCopyForm.razor` | Edition fields (ISBN, format, publisher, date, cover) + copy condition |
| `ActionError.razor` | The alert that shows a ViewModel's `Error` (a `DomainRuleException` or `NotFoundException` message) where the user acted |
| `AIProviderToggle.razor` | Dropdown to switch AI provider at runtime + call counter badge |
| `HelpDialog.razor` | Static help note for a `HelpTopic` (series order, Add book, Bulk add), opened from the ? button beside a page title; links to the matching manual section |

## Services

> **Note:** the catalog/wishlist snapshots and the four per-entity merges listed
> below live in `BookTracker.Application` — reads as `Get*` query handlers, writes
> as transactional `Merge*` commands. They are described here for their **domain
> behaviour**; each entry names the handler's location.

### GetCatalogSnapshot
*`BookTracker.Application/Catalog/GetCatalogSnapshot.cs` (query handler).*
Projects the catalog into the slim wire-format `CatalogSnapshot` consumed by Bookshelf (MAUI) and `/bookshop` (PWA). Carries Books (with nested Editions + Works for Bookshelf's result view — each `WorkSnapshot` carries its per-book `Order` so an anthology's works render in the same capture / user-reordered order as the web; the mobile cache sorts `Order` then `WorkId` so rows without an order fall back to `WorkId` order), Authors (with canonical/alias rollup counts), Series (always full-listed regardless of `since`), and the `LatestUpdatedAt` watermark + `DeletedIds[]` tombstones for delta-sync. The `?since=` filter is a B-tree seek on `IX_Books_UpdatedAt`; tombstones come from `IgnoreQueryFilters().Where(DeletedAt > since)` since the soft-delete filter would otherwise hide them. A Book removed from the collection (it has copies and none is owned) is left out of `Books` and, on a delta, reported in `DeletedIds` when its `UpdatedAt` is after `since`; restoring a copy bumps `UpdatedAt`, so the Book returns in the next delta as an upsert.

### GetWishlistSnapshot
*`BookTracker.Application/Catalog/GetWishlistSnapshot.cs` (query handler).*
Read-only wishlist projection for `/api/wishlist-snapshot`. Bookcase web remains the canonical write surface — add/remove/edit happen there. `/bookshop` and Bookshelf's Wishlist tab (`WishlistPage`) consume this DTO read-only and synthesise a local "bought" flag that self-heals on each catalog refresh.

### BookCoverStorage
Mirrors upstream cover URLs (Open Library / Google Books / Trove) into Azure Blob Storage so renders never depend on upstream latency. Fetches only `https` URLs with a DNS host name on the default port, refuses hosts that resolve to loopback, private, link-local, shared-address-space or multicast addresses (checked in the connect callback, so the connection goes to the checked address), and follows at most three redirects, re-checking each hop (`CoverFetchPolicy`); a refused URL is skipped with a logged warning (user info stripped from the logged URL) and the row keeps its upstream URL. The same URL rule (`CoverFetchPolicy.IsAcceptableCoverUrl`) applies when a form saves a cover URL (the `[CoverUrl]` attribute on the Add page inputs and a field `Validation` plus a Save guard on the book and edition dialogs, which apply it only to a changed URL so a stored one stays saveable) and when an ISBN lookup returns one (the first provider cover URL that passes it wins; none passing leaves the cover empty). Downloads only responses whose `Content-Type` is an allowed raster type (`image/jpeg`, `image/png`, `image/gif`, `image/webp`) and at most 10 MiB (checked against `Content-Length` and again while reading the stream); anything else is skipped with a logged warning and the row keeps its upstream URL. Normalises via SkiaSharp (JPEG, max 1200px long edge; an allowed type that SkiaSharp cannot decode is skipped with a logged warning and the row keeps its upstream URL; non-raster types such as SVG are never stored), uploads to the `book-covers` container, swaps the URL on `Edition.CoverUrl` / `Book.DefaultCoverArtUrl` to the blob URL.

`CoverMirrorBackgroundService` (hosted service) polls every 30s for un-mirrored URLs and processes them in batches of 50. Handles both the initial backfill and ongoing mirroring. `MirrorFromUrlAsync` classifies each attempt as mirrored, already managed, a permanent refusal (refused URL or redirect, too many redirects, a 4xx other than 408 and 429, a disallowed content type, over the size cap, undecodable) or a transient failure (408, 429, 5xx, timeout, network or blob-upload error). Each unsuccessful attempt is recorded in the `CoverMirrorState` table (one row per Edition or Book cover, keyed by target kind and id, holding the URL, attempt count, last and next attempt times and last outcome; not part of the Book aggregate, so it never bumps `Book.UpdatedAt`). A transient failure is retried on a backoff that starts at 1 minute and doubles per attempt up to 24 hours (`CoverMirrorBackoff`); a permanent refusal is not retried while the row keeps that URL. A changed URL makes the row due again at once with the attempt count restarted, a successful mirror deletes the state row, and every tick deletes state rows whose Edition or Book no longer exists (a soft-deleted Book counts as gone). The due-row queries and state writes live in `CoverMirrorQueue`. Local dev uses Azurite on `localhost:10000`; prod uses a real Storage Account provisioned by `infra/modules/cover-storage.bicep`. `CoverBlobServiceClientFactory` builds the blob client from `CoverStorage:ConnectionString` (account key, held in Key Vault in Azure) when it is set, and otherwise from `CoverStorage:ServiceUri` (the account's blob endpoint) with `DefaultAzureCredential`, which in App Service is the slot's managed identity (Storage Blob Data Contributor on its own container); cover storage is enabled when either is set. The container is created with blob-level public read on first use if it is missing.

### BookUpdatedAtInterceptor
`SaveChangesInterceptor` registered on the DbContextFactory. Walks `ChangeTracker.Entries()` on every save; bumps `Book.UpdatedAt` whenever any aggregate entity (Book itself, Edition, Copy, Loan, Work, WorkAuthor, BookTag join, Tag rename) changes. Special-cases skip-nav collection changes on Book (`book.AddTag(tag)` leaves Book.State = Unchanged but the Collection is IsModified). Single source of truth — save sites don't need to remember the discipline.

### BookLookupService
Looks up book metadata by ISBN. Tries Open Library first, falls back to Google Books, then Trove (NLA) as a coverage-of-last-resort for self-published / Australian titles the other two tend to miss. Trove is skipped silently when no API key is configured. Returns `BookLookupResult` with title, author, publisher, genres, cover URL, etc.

### Duplicate detection
*The `GetDuplicateReport` query and the `SweepOrphanedDismissals`, `DismissDuplicatePair` and `RestoreDismissedDuplicate` commands in `BookTracker.Application/Duplicates/`.*
`GetDuplicateReport` scans the library for candidate duplicate pairs across Authors, Works, Books, and Editions and returns a `DuplicateReport`; it is read-only (every read `AsNoTracking()`). Authors match on either normalised full name *or* shared surname + first-name initial (so "Doug Preston" / "Douglas Preston" / "D Preston" all surface together). Works, Books, and Editions use exact-after-normalisation (`DuplicateNormalization`). Dismissed pairs are persisted in `IgnoredDuplicate` (polymorphic table, unique on `(EntityType, LowerId, HigherId)`) and come back on their pair as `Dismissed`. `DismissDuplicatePair` stores a pair lower-id-first and is a no-op for equal ids or an existing dismissal; `RestoreDismissedDuplicate` deletes a dismissal and is a no-op when it is gone. `SweepOrphanedDismissals` deletes dismissals whose ids no longer name an existing row; `DuplicatesViewModel` dispatches it before `GetDuplicateReport` on every load of `/duplicates`.

### MergeAuthors
*The `MergeAuthors` command + `GetAuthorMergePreview` query in `BookTracker.Application/Authors/`; compatibility check shared via `AuthorMergeCompatibility`.*
Merges two Author rows after user review. Refuses when the two authors resolve to different canonicals (user must resolve aliases on `/authors` first). Otherwise runs in one transaction: moves the loser's `WorkAuthor` credits to the winner through `Work.AssignAuthorship` (deduplicated by Work and Role, so distinct roles survive), re-points external aliases with `MarkAliasOf`, clears any `IgnoredDuplicate` rows mentioning the loser, deletes the loser. One edge case: when the winner is itself an alias of the loser, winner is promoted to canonical (`PromoteToCanonical`) before the delete so its `CanonicalAuthorId` doesn't dangle. Returns a result with reassignment counts + a flag for the promotion case.

### MergeWorks
*The `MergeWorks` command + `GetWorkMergePreview` query in `BookTracker.Application/Works/`.*
Merges two Work rows after user review. **Auto-fill-empties** semantics: any winner field that's null/empty gets taken from loser (Subtitle, FirstPublishedDate+Precision pair, Synopsis+SynopsisSource pair); Genres are unioned. Fields the winner already has are preserved. The VM's `EnrichmentHints` surfaces exactly what will move so the user can override (by editing the winner) before confirming. Refuses if the two Works credit different author sets (`WorkAuthors`). Transactional: for each Book attached to the loser, adds the winner through `Book.AttachWork` if not already present, then calls `loser.LeaveAllBooks()`, which deletes the `BookWork` rows (the winner's blanks come from `FillBlanksFrom` and its genres from `AdoptGenresFrom`); clears any `IgnoredDuplicate` referencing the loser; deletes the loser Work. The "Book contains both" count is surfaced in preview + result so the UI can flag that those Books will just lose the loser attachment (winner stays).

### MergeEditions
*The `MergeEditions` command + `GetEditionMergePreview` query in `BookTracker.Application/Books/`.*
Merges two Edition rows belonging to the same Book after user review. Same shape as MergeWorks: transactional, auto-fill-empties (ISBN, DatePrinted+Precision pair, CoverUrl, PublisherId), moves the loser's copies with `winner.AdoptCopiesFrom(loser)` (fields via `FillBlanksFrom`), clears stale `IgnoredDuplicate` rows, deletes the loser Edition. Refuses cross-Book merges (if the Editions are really the same, the Books themselves are duplicates and the Book-level merge should happen first).

### MergeBooks
*The `MergeBooks` command in `BookTracker.Application/Books/`; loser-side soft-delete.*
Merges two Book rows. Reassigns Editions (which carry their Copies) via `Edition.BookId`, unions Works and Tags (dedup by ID), auto-fills empty winner fields (Notes, DefaultCoverArtUrl, Synopsis with its SynopsisSource, Rating — where `Rating == 0` is treated as "unrated" since the stars-1-to-5 UI can't produce an active 0 — and, for a series-less winner, the loser's `SeriesId`, `SeriesOrder` and `SeriesOrderDisplay`). Transactional; clears stale `IgnoredDuplicate` rows; soft-deletes the loser Book with `loser.SoftDelete()` (which sets its `DeletedAt`, so the catalog snapshot reports it in `deletedIds[]`). Every write goes through Book's methods (`UpdateNotes`, `SetCover`, `SetSynopsis`, `Rate`, `AssignToSeries`, `AttachWork`, `AdoptTagsFrom`, `MoveEditionsTo`, `SoftDelete`) and `Work.RemoveFrom`. No structural incompatibility path — the Edition unique-ISBN index is global so two Books can never hold editions with overlapping non-null ISBNs. Any resulting no-ISBN Edition duplicates (same format/publisher/date) surface on `/duplicates` for separate cleanup.

### SearchWorks
*The `SearchWorks` query in `BookTracker.Application/Works/`.*
Typeahead-style substring search across Works. Min 2 chars (after trimming); case-insensitive via `ToLower()` on both sides. Ranks starts-with matches above contains-anywhere, alphabetical within. `ExcludeBookId` lets the attach-existing-Work UI exclude Works already attached. Returns up to `Max` results (both callers, the Add page and Book Detail's Add Work dialog, pass 20).

### SeriesMatchService
Local series detection after ISBN lookup. The rules live in `BookTracker.Web/Services/SeriesMatchService.cs`; its reads are the `GetSeriesMatchCandidates` query in `BookTracker.Application/Series/`, sent through `IDispatcher`. When the lookup returned series data, that series is matched by name to a local series, or proposed as a new one. Otherwise:
1. Author already has a series — suggests it
2. Author has multiple series — matches by title
3. Author has 2+ ungrouped books — suggests creating a collection
4. Title contains series indicators (Book #, Vol., Part II)

### AI Assistant (IAIAssistantService)
Multi-provider architecture with runtime switching via `AIProviderFactory`.

**Providers:**
- `AnthropicAIAssistantService` — Anthropic API direct. Sonnet for fast ops, Opus for deep analysis. Prompt caching via `CacheControlEphemeral`.
- `MicrosoftFoundryAIAssistantService` — Claude via Microsoft Foundry. Same Anthropic SDK with custom endpoint. Uses Azure credits.
- `AzureOpenAIAssistantService` — GPT-4o via Azure OpenAI SDK. Single deployment for all operations.

**Library facts:** the providers take `IDispatcher` and read the library through the queries in `Application/Ai/`: `GetGenreTaxonomy` (genre suggestions), `GetUnseriesedBooksForAi` plus `GetSeriesList` (collection suggestions), `GetAiLibraryProfile` (shopping list: top authors, top genres, highly rated books, and the series gaps from `GetSeriesGaps`, the same rule as the `/wishlist` series-gaps section) and `GetLibraryProfileForAdvisor` (book advisor).

**Shared logic:** `AiPromptContext` renders those read models into the prompt text, and `SharedParsers` holds the prompt templates and the JSON parsing; all three providers use both.

**Usage and cost:** after every successful call each provider dispatches `RecordAiUsage` (`Application/Ai/`), which writes one `AiUsage` row: provider name, model (the model id for Anthropic, the deployment name for Azure OpenAI and Microsoft Foundry), operation (`SuggestGenres`, `SuggestContents`, `SuggestCollections`, `SuggestShoppingList`, `AssessBook`, `ExtractIsbn`, `ReadBookFromImage`, `CheckCoverImage`) and the input and output token counts the provider reported, stamped with the UTC time and, for a call made inside `AiUsageScope.BeginTidyRun`, with that tidy-up run's id (`TidyRunId`, null for every other call). A response with no usage block records nothing (one warning per service instance), and a failure while recording is logged and never fails the AI call. `GetAiUsageSummary` groups the rows in SQL by provider and model, once for the current UTC month and once for all time, and prices each line from `AI:Prices` (US dollars per million input and output tokens, keyed by model string, case-insensitive; `AiUsageCost.Compute`); a model with no price shows its tokens with a null cost. `/assistant` shows one line of this month's totals across providers ("This month: 12 calls, 84,210 in / 6,120 out tokens, about $0.35", plus a count of models without a price), loaded with the page and refreshed after each AI action; the per-circuit `CallCount` chip in `AIProviderToggle` is unchanged. `AiUsage` is bookkeeping outside every aggregate, so a usage row never bumps `Book.UpdatedAt`.

**Tidy-up proposals:** the AI tidy-up pass keeps its runs in `TidyRun` (kind, start and finish, dollar and book limits, books examined, dollars spent, state and stop reason) and its suggestions in `TidyProposal` (kind, a subject key such as `book:12`, display label, current and proposed values as display text, a JSON payload, a one-line reason, a 0–100 confidence, `Waiting` / `Accepted` / `Rejected` with the decision time). Both are bookkeeping outside every aggregate, so neither bumps `Book.UpdatedAt`. `TidyProposal.Create` validates the fields and computes the fingerprint, the hex SHA-256 of kind, subject key and payload; `Accept` and `Reject` work only on a waiting proposal. The commands and queries live in `Application/Tidy/`. `RecordTidyProposals` adds a run's suggestions and returns how many it kept: it skips a fingerprint already on record for the kind in any state (so a rejected suggestion never returns), a subject that already has a waiting proposal of the kind, and repeats of a subject within the batch; a unique index on `(Kind, Fingerprint)` and a filtered unique index on `(Kind, SubjectKey) WHERE State = Waiting` back both rules. `AcceptTidyProposal` hands the proposal to the `ITidyProposalApplier` for its kind (every implementer in the Application assembly is registered by `AddApplicationLayer()`), which makes the change by dispatching the existing commands, and marks it accepted only when the applier returns; already decided, no applier for the kind, or an applier that throws give a failed `TidyDecisionResult` and leave the proposal waiting. `AcceptTidyProposals` does the same for a list, one result per id, carrying on past failures. `RejectTidyProposal` marks a waiting proposal rejected. `GetTidyProposals` lists proposals by optional kind and state, ordered by kind then subject label, without the payload or fingerprint; `GetTidyRuns` lists runs newest first.

**Tidy-up runs:** `TidyRun.Start` makes a running run (dollar limit above zero and at most $10,000, rounded to the cent; book limit at least one), and `Finish`, `Stop` and `Fail` end it, only from Running, a stop or failure with a reason cut to 500 characters. `StartTidyRun` refuses while any run is running, so there is one at a time; `StopTidyRun` stops one by hand ("Stopped by hand"). `TidyRunner` (`Services/Tidy/`, a hosted service that goes through `IDispatcher` only) first sends `FailInterruptedTidyRuns` with its process's start time, which fails every run an earlier process left running ("Interrupted by an app restart"), then every 3 seconds picks up the running run (`GetRunningTidyRun`) and works through the book ids of the `ITidyStrategy` registered for its kind (none fails the run). Before each book it re-reads the run and ends its work if the run is no longer running, stops at the book limit ("Book limit reached"), and stops when the spend has reached the dollar limit ("Dollar limit reached"). It then calls the strategy's `ExamineAsync` inside `AiUsageScope.BeginTidyRun`, records the suggestions with `RecordTidyProposals`, and records the books examined and the spend (`RecordTidyRunProgress`); out of books, it finishes the run (`EndTidyRun`, which leaves a run that has already ended as it is, so a stop by hand is never overwritten). The spend is `GetTidyRunSpend`: the run's own `AiUsage` rows summed by model and priced with `AiUsageCost.Compute` from `AI:Prices`; a model with no price fails the run, naming the model. A strategy makes at most one AI call per book, so a run spends at most one call past its dollar limit. An exception fails the run with its message and is logged; shutdown leaves the run for the next start's sweep. Strategies register as Scoped `ITidyStrategy`, one per kind, through `AddTidyStrategy<T>(kind)`, which also registers a singleton `TidyStrategyRegistration(kind)`; `/tidy` lists the kinds a run can start for from the registrations, so the page never builds a strategy or the AI provider behind it. Strategies serialise their payloads deterministically because the fingerprint hashes the payload as written. `RecordTidyRunProgress` also records the book as one of the run's `TidyRunExaminedBook` rows (one per run and book, so a book examined again is not counted twice), and a run picked up again after `EndTidyRun` itself failed reads them (`GetTidyRunExaminedBookIds`) and skips exactly those ids, so no book is paid for twice or missed, however the strategy's list or the library has changed in between.

**Book genres (tidy kind `BookGenres`):** `BookGenresTidyStrategy` (`Services/Tidy/Genres/`) gives one proposal per book (subject `book:{id}`) for the genres of its works. `BookGenreRules` (`Application/Tidy/Genres/`, pure functions) flags a book with no genre on any work, a work carrying a genre together with one of its own ancestors, and fiction genres on a `NonFiction` book or non-fiction genres on a fiction one. The genre list records no fiction flag, so a genre is classed by the name of its top-level ancestor against two lists in the rules; Poetry, Performing Arts and roots added by hand are neutral and never flag. `GetBookIdsAsync` returns the flagged books by id, then all others by id, so the run's book limit takes the flagged ones first. `ExamineAsync` makes one `SuggestGenresAsync` call per book (flagged or not), keeps only names in the taxonomy, takes a non-empty answer as the genres of the book's first work, drops from every work a genre whose ancestor it also carries, and proposes nothing when no work changes. The payload is `{"works":[{"workId":1,"genreIds":[2,3]}]}` with the changed works by id and ids ascending (`BookGenresPayload`). `BookGenresApplier` dispatches `SetBookWorkGenres`, which sets each work's genres through `Work.SetGenres` in one save and throws `NotFoundException` for a gone book, work or genre and `DomainRuleException` for a work no longer in the book; `BookUpdatedAtInterceptor` bumps the book when only a work's genre collection changed.

**Genre merge (tidy kind `GenreMerge`):** `GenreMergeTidyStrategy` (`Services/Tidy/Genres/`) proposes merging a genre into a near-duplicate, with no AI call. The ids it works in are genre ids, not book ids: `TidyRunExaminedBook` has no FK to `Book`, and the run's "book limit" counts genres for this kind. `GenreNameRules.FindMerges` (`Application/Tidy/Genres/`, pure functions over `GetGenreList`) pairs two genres when their normalised names are equal (lower case, `&` read as "and", everything but letters and digits dropped, one trailing plural dropped: `ies` to `y`, `es` after s, x, z, ch or sh, or a final `s` not after another `s`) or, for names of at least 6 normalised characters, one insertion, deletion or substitution apart. A genre is never paired with its own ancestor or descendant. The genre with fewer works is the source, a tie sending the higher id into the lower, so each source has one proposal, going to its best match (same name before one character apart, then most works, then lowest id). `GetBookIdsAsync` returns the source ids ascending and `ExamineAsync` rebuilds the list for that source. The subject is `genre:{sourceId}`, the payload `{"sourceId":2,"sourceName":"...","targetId":1,"targetName":"..."}` (`GenreMergePayload`), confidence 70 for equal names and 50 for one character apart, and the reason names the rule and both work counts. `GenreMergeApplier` throws `DomainRuleException` when the subject or payload is unreadable, or when either genre is gone or no longer has the payload's name (ordinal); otherwise it dispatches `MergeGenre` and turns a refused result into a `DomainRuleException` carrying its message.

**Genre rename (tidy kind `GenreRename`):** `GenreRenameTidyStrategy` proposes a tidier name for a badly formatted genre, with no AI call, and works in genre ids the same way. `GenreNameRules.TidyName` trims, collapses runs of whitespace and, when the letters are all lower case or all upper case (more than three letters), capitalises each word except "and", "of", "the" and "in" after the first; a mixed-case name keeps its casing. A genre whose tidy name equals its name gets no proposal, nor does one whose tidy name is another genre's name compared case-insensitively (that is a merge). `GetBookIdsAsync` returns the genres that would change by id. The subject is `genre:{id}`, the payload `{"genreId":3,"currentName":"...","proposedName":"..."}` (`GenreRenamePayload`), confidence 90 for a whitespace fix and 75 when the casing changes. `GenreRenameApplier` returns without change when the genre is already on the proposed name, throws `DomainRuleException` when the subject or payload is unreadable or the genre is gone or no longer has the current name, and otherwise dispatches `RenameGenre`, turning a refused result into a `DomainRuleException`.

**Missing works (tidy kind `MissingWorks`):** `MissingWorksTidyStrategy` (`Services/Tidy/Works/`) proposes the works a book seems to contain and does not list, one proposal per work so each is accepted or rejected alone with its own confidence. `GetMissingWorksCandidates` (`Application/Tidy/Works/`) returns, by id, the books with two or more works or with one of `CollectionWords` (stories, tales, collected, collection, anthology, omnibus, selected) in the title or the first work's subtitle. `ExamineAsync` makes one `SuggestContentsAsync` call per book (the librarian prompt and its tolerant parser are in `SharedParsers`; a single novel gets an empty list, confidence is clamped to 0-100 and entries are capped at 60) and records every entry whose normalised title (`DuplicateNormalization.Title`) is not on the book and not repeated earlier in the answer, however low its confidence. The subject is `book:{id}:work:{16 hex of SHA-256 of the normalised title}` (`MissingWorksSubject`), so entries of one book do not displace each other as the single waiting proposal per subject; the reason names the entry's place in the list ("Entry 2 of 9") and its note or the overall reasoning. The payload is `{"title":"...","authors":["..."],"year":1980}` (`MissingWorkPayload`), crediting the entry's author or else the book's. `MissingWorkApplier` reads the book with `GetBookContents` and does nothing when a work with the same normalised title is already on it (applying twice adds once); otherwise it attaches (`AttachWorkToBook`) a library work found by `FindLibraryWork` with the same normalised title and first Author-role author, or else creates one (`CreateWorkOnBook`) with the payload's authors (the book's first work's when it has none), a first-published date of 1 January of the year with year precision, and the first work's genres. A gone book throws `NotFoundException`; an unreadable subject or payload, or no author to credit, throws `DomainRuleException`.

**Covers (tidy kind `Cover`):** `CoverTidyStrategy` (`Services/Tidy/Covers/`) proposes a cover for each edition whose cover is missing or unsuitable, one proposal per edition so each is accepted or rejected alone. It makes at most one AI call per book, a vision check of a doubtful cover (described below). `GetCoverTidyCandidates` (`Application/Tidy/Covers/`) returns, by id, every live book with an edition that is not user-supplied, with or without a cover. `GetBookCoverEditions` reads one book's title, first work's first Author-role name, default cover and every non-user-supplied edition (id, ISBN, format, URL, how many other books share the URL, and a flag the database sets: `NoCover` for a blank `CoverUrl`, `SharedUrl` for a `CoverUrl` that a non-user-supplied edition of a different live book also has, a provider placeholder, otherwise none); editions of a soft-deleted book are not counted towards sharing, and two editions of one book sharing a URL are not flagged. An edition with a cover and no database flag is checked on its image: the strategy downloads it once through `ICoverImageDownloader`, the cover mirror's own safe download (`BlobBookCoverStorage`, one path for both: https and public hosts only, at most three redirects, an allowed raster type, 10 MiB, the client timeout; it works whether or not blob storage is enabled), and records the SHA-256 of the bytes with the edition id and the URL it came from (`RecordCoverImageHash`) in the `CoverImageHash` table (one row per edition, keyed by edition id, overwritten on each download; no FK to the Edition and not part of the Book aggregate, so it never bumps `Book.UpdatedAt`; the strategy sweeps the rows of editions that are gone, or of soft-deleted books, with `SweepCoverImageHashes` when a cover run reads its book list). Mirrored blobs are named per edition, so a provider placeholder escapes the `SharedUrl` check once the mirror has copied it; the hash catches it instead. When another live book has an edition, not user-supplied, whose recorded hash for its current URL is the same (`GetSameCoverImageBookCount`; a hash recorded for a URL the edition no longer has never counts), the edition is flagged `SameImage`, ahead of the size checks. This catches duplicates among covers already downloaded, so a pair whose first member was examined after the second is caught by the next run. Otherwise the image is measured with `CoverImageProcessor.Measure`: a long edge under 150 px is flagged `TooSmall`; otherwise a width over height ratio above 1.0 or below 0.4 is flagged `WrongShape`. An edition left with no flag gets no proposal, and one whose cover cannot be downloaded, or (when it is not the same image) decoded, gets none either (a warning is logged and the run goes on). `ExamineAsync` takes each flagged edition in id order and uses the first of these that finds a URL different from the current one: the catalogue's cover for the edition's ISBN (`LookupByIsbnAsync`, confidence 90); another Open Library edition of the same work with a cover (`GetWorkEditionsAsync`, preferring the edition's own ISBN, confidence 60), the work being the ISBN lookup's `WorkKey` or, when that lookup found nothing or gave no work, the first title search result whose normalised title equals the book's. For an image flag (`SameImage`, `TooSmall`, `WrongShape`) each candidate URL (the catalogue's, then at most `MaxCandidateDownloads`, five, other editions of the work) is downloaded through the same downloader and passed over when it cannot be downloaded or decoded, is itself too small or the wrong shape, or has the current cover's SHA-256. Otherwise a "needs a photo" proposal with no URL (confidence 100 for no cover, 80 for a shared URL or the same image, 70 for a too small or wrong-shaped one). The reason of `SameImage` names how many other books share it ("The same image is on 2 other book(s), likely a provider placeholder.") and that of a size flag the measured size ("The cover is 100x149 px, too small for a book."). A cover flagged by its image (`SameImage`, `TooSmall`, `WrongShape`) is doubtful rather than certainly wrong, so the first such edition of a book, in id order, gets an AI check once its proposal is built: the bytes already downloaded are converted to a JPEG with `CoverImageProcessor.Process` (no call when they cannot be) and sent with the book's title and author to `IAIAssistantService.CheckCoverImageAsync`, a fast-model vision call recorded as a `CheckCoverImage` `AiUsage` row, which answers whether the image is a cover of that book with a confidence from 0 to 100 and a reason. `NoCover` and `SharedUrl` editions are never checked, nor are later doubtful editions of the same book, even when the first one could not be converted. An answer under 50 confidence, a null answer (an unusable reply) or a failed or timed-out call leaves the proposal, replacement or "needs a photo", as it was. "Not a cover of this book" raises the proposal's confidence by 15 (at most 100) and "looks like a real cover" lowers it by 30 (at least 10); either way the model's reason is appended to the proposal's ("AI check: not a cover of this book (...)."). The subject is `edition:{id}` (`CoverSubject`) and the payload `{"editionId":12,"url":"https://..."}`, or `"url":null` for "needs a photo" (`CoverPayload`). `CoverApplier` reads the edition with `GetEditionCoverState`: an unreadable payload, or a subject and payload naming different editions, throws `DomainRuleException`; a gone edition (or one of a soft-deleted book) throws `NotFoundException`; an edition that has become user-supplied since is refused with a `DomainRuleException` and left alone. A payload with no URL, or an edition already on the URL, changes nothing; otherwise it dispatches `SetEditionCover` with `IsUserSupplied` false, and `SetBookCover` too when the book's default cover is blank or the edition's old URL. The cover mirror then replaces the upstream URL with a stored copy on its own.

**Synopsis from the catalogues (tidy kind `WorkSynopsisLookup`):** `WorkSynopsisLookupTidyStrategy` (`Services/Tidy/Synopsis/`) makes no AI call. For each live book `GetSynopsisLookupCandidates` returns (exactly one work with no synopsis and an edition with an ISBN, by id; multi-work books and books without an ISBN are skipped) it looks up the first three ISBNs in edition order with `LookupByIsbnAsync` and proposes the first cleaned catalogue description with its provider (confidence 90, subject `work:{id}`, payload `{"workId":..,"text":..,"source":"OpenLibrary"}`); a work that has gained a synopsis since is never proposed against. `WorkSynopsisLookupApplier` dispatches `FillWorkSynopsisFromCatalogue`, which calls `Work.FillSynopsisFromCatalogue` and refuses with a `DomainRuleException` when the work already has a synopsis of any source or the source is not a catalogue.

**Tidy catalogue synopses (tidy kind `WorkSynopsisTidy`):** `WorkSynopsisTidyStrategy` (`Services/Tidy/Synopsis/`) lightly edits catalogue synopses that look messy. `GetSynopsisTidyCandidates` returns every work in a live book whose synopsis source is Open Library, Google Books or Trove, with its text and its first (lowest-id) live book, leaving out a work that has a waiting `WorkSynopsisTidy` proposal (subject `work:{id}`) or a rejected one while its source is still a catalogue, so a rejected suggestion is not asked about again and a waiting one is not paid for twice; the pure `SynopsisMessRules` (`Application/Tidy/Synopsis/`, no AI) flags leftover markup, a quoted review with an attribution, marketing phrases, a cut-off ending (an ellipsis or no closing punctuation) and text over 1500 characters, and the run's books are the first books of the flagged works, by id. `GetBookSynopsisTidy` reads one book's catalogue-synopsis works whose first book it is, with the same waiting-or-rejected exclusion; the first flagged one in work order gets one `IAIAssistantService.TidySynopsisAsync` call (fast model, `TidySynopsis` `AiUsage` row), sent the title, lead author and the text after `SynopsisCleaner`. Only one work per book is asked about, keeping the runner's one call per examine. The model answers `{"fine":true}` (no proposal) or `{"fine":false,"synopsis":..}`; an unusable answer, the same text back, or text over 4000 characters makes none. The proposal (confidence 70, subject `work:{id}`) shows the old text beside the new, and its payload `{"workId":..,"before":..,"text":..}` keeps both. `WorkSynopsisTidyApplier` dispatches `TidyWorkSynopsis`, which refuses with a `DomainRuleException` when the stored synopsis no longer equals the payload's before text, then calls `Work.TidySynopsis`, which refuses unless the current source is a catalogue and records the text as `Ai`. Manual and AI text is never examined or replaced.

**Suggest missing synopses (tidy kind `WorkSynopsisSuggest`):** `WorkSynopsisSuggestTidyStrategy` (`Services/Tidy/Synopsis/`) asks the AI to write a synopsis, from its own knowledge alone, for works that have none. `GetSynopsisSuggestCandidates` returns every work in a live book with no synopsis (source `None`) and its first (lowest-id) live book, leaving out a work that has a waiting or rejected `WorkSynopsisSuggest` proposal (subject `work:{id}`), so a rejected suggestion is not paid for again and a waiting one not twice; the run's books are those first books, by id. `GetBookSynopsisSuggest` reads one book's no-synopsis works whose first book it is, with the same exclusion, as `SynopsisSuggestWork` read models (title, subtitle, authors in order, first-published year, the book's series name and place, genre names) in one `AsNoTracking` projection. The first in work order gets one `IAIAssistantService.SuggestSynopsisAsync` call (fast model, `SuggestSynopsis` `AiUsage` row, no web search or tools), sent only those facts as JSON strings. The system prompt asks for 2 to 4 plain, spoiler-free sentences, forbids guessing from the title, series or genres, and prefers "not known" whenever the model is not sure it knows this work by this author. The model answers `{"known":false}` (no proposal) or `{"known":true,"synopsis":..}`; an unusable answer or text over 4000 characters makes none. Only one work per book is asked about, keeping the runner's one call per examine. The proposal (confidence 60, subject `work:{id}`, empty current value) shows the suggested text with the note "Written from the model's own knowledge; no catalogue text." as its reason, and its payload `{"workId":..,"text":..,"basis":"modelKnowledge"}` records that basis. `WorkSynopsisSuggestApplier` dispatches `SuggestWorkSynopsis`, which refuses with a `DomainRuleException` when the work has gained a synopsis since, then calls `Work.SuggestSynopsis`, which refuses unless the work has no synopsis and records the text as `Ai`.

**Suggest book synopses (tidy kind `BookSynopsisSuggest`):** `BookSynopsisSuggestTidyStrategy` (`Services/Tidy/Synopsis/`) asks the AI, from its own knowledge alone, what is particular about a book as an object or collection, for books with no book synopsis where there plausibly is something: `GetBookSynopsisSuggestCandidates` returns, by id, every live book with no synopsis (source `None`) that holds two or more works, or one work whose title differs from the book's (trimmed, ignoring case), leaving out a book with a waiting or rejected `BookSynopsisSuggest` proposal (subject `book:{id}`), all in SQL. A single-work book of the same title is skipped, as it shows its work's synopsis. `GetBookSynopsisSuggestFacts` applies the same filter to one book and projects, `AsNoTracking`, a `BookSynopsisSuggestBook` (title, work count, the first 12 works in book order with their authors and first-published years, series name and place, its editions' publishers and formats), or null when the book is gone or no longer a candidate. Each book gets one `IAIAssistantService.SuggestBookSynopsisAsync` call (fast model, `SuggestBookSynopsis` `AiUsage` row, no web search or tools), sent only those facts as JSON strings. The system prompt asks for 1 to 3 plain, spoiler-free sentences on what the book gathers and why this omnibus, collection or edition exists, not the stories, forbids guessing from the title, works or series, and prefers "not known" whenever the model is not sure it knows the book. The answer is the same `{"known":false}` or `{"known":true,"synopsis":..}` as the work kind, read by the same parser; an unusable answer or text over 4000 characters makes no proposal. The proposal (confidence 60, subject `book:{id}`, empty current value) carries the same "Written from the model's own knowledge" note, and its payload `{"bookId":..,"text":..,"basis":"modelKnowledge"}` records that basis. `BookSynopsisSuggestApplier` dispatches `SuggestBookSynopsis`, which throws `NotFoundException` when the book is gone or soft-deleted and refuses with a `DomainRuleException` when it has gained a synopsis since, then calls `Book.SuggestSynopsis`, which refuses unless the book has no synopsis and records the text as `Ai`.

| Method | Speed | Purpose |
|--------|-------|---------|
| `ExtractIsbnFromImageAsync` | Fast | OCR ISBN from photo (vision API) |
| `SuggestGenresAsync` | Fast | Suggest genres from preset taxonomy (the AI Assistant's genre pass; Bulk Add behind its "Ask AI for genres" switch) |
| `SuggestCollectionsAsync` | Fast | Suggest series/collection groupings |
| `SuggestShoppingListAsync` | Fast | Recommend books based on library patterns |
| `AssessBookAsync` | Deep | Suitability assessment for a book/author |

### AIProviderFactory
Scoped factory managing provider lifecycle. Auto-detects available providers from config (checks for API keys). Supports runtime switching via `SwitchProvider()`.

## ISBN capture

### Barcode scanning
ISBN barcodes (EAN-13/EAN-8) are scanned via the `html5-qrcode` library (v2.3.8, static JS under `wwwroot/lib/`). A JS interop wrapper (`barcode-scanner.js`) manages the scanner lifecycle with 3-second debounce on duplicate scans. The scanning viewport is optimised for 1D barcodes (wide and short, `aspectRatio: 2.0`). Used on Bulk Add (through JS interop from the page) and on `/bookshop` (driven by `bookshop-page.js`).

### Photo ISBN OCR
For older books without barcodes, `photo-capture.js` opens the camera for a still photo. The image is scaled to max 800px, compressed to 70% JPEG, and sent to the active AI provider's `ExtractIsbnFromImageAsync` for vision OCR. SignalR max message size increased to 512KB for image transfer.

## UI component library

Two UI libraries are in use side by side: **MudBlazor 9** (`BookTracker.Web.csproj`) and Bootstrap. The split:

- **Pages using MudBlazor:** Home, Library list (`/books`), Book Add, Book Bulk Add, Book Detail (`/books/{id}`) and its dialogs (BookEditDialog, WorkEditDialog, EditionFormDialog, CopyFormDialog, AddWorkDialog), Authors and Author Detail, Publishers, Loans, Shelf order, and the `MudGenrePicker` + `MudAuthorPicker` + `MudContributorPicker` shared components. These use `MudCard`, `MudButton`, `MudText`, `MudContainer`, `MudDialog`, `MudAutocomplete`, etc.
  - `MudAuthorPicker` handles `Role=Author` contributors (the dominant case). `MudContributorPicker` is its sibling for non-Author roles (editor / translator / illustrator / etc.) — used on every Work-editing surface (Add Book single-Work + per-collection-row, AddWorkDialog, WorkEditDialog). The two-picker split keeps the common single-Author case zero-cost while making editor / translator / illustrator credit explicit when needed; see `AuthorRole` in `BookTracker.Data/Models/WorkAuthor.cs` for the role list.
- **Pages on Bootstrap:** Series list and edit, Wishlist, AI Assistant, Bookshop, the Duplicates list and the author / work / edition merge pages. The navbar in `MainLayout.razor` is Bootstrap.
- **Conversion policy:** no deadline — a Bootstrap page converts to MudBlazor when it is touched for another reason. Low-traffic pages may stay Bootstrap indefinitely.
- **Coexistence:** both stylesheets are loaded in `App.razor`. MudBlazor's four root providers (`MudThemeProvider`, `MudPopoverProvider`, `MudDialogProvider`, `MudSnackbarProvider`) sit in `MainLayout.razor` — harmless on Bootstrap-only pages. Each page picks one lane.
- **Theme:** custom "warm library" palette in `BookTracker.Web/Theme/BookTrackerTheme.cs` (oxblood / antique brass / forest / parchment / espresso). Applied globally via `<MudThemeProvider Theme="BookTrackerTheme.Default" />`. Dark mode not wired yet.

## Mobile responsiveness (Bookcase web)

Key mobile workflows: barcode scanning, library search, the wishlist. Pages use the `d-none` / `d-md-*` breakpoint utility classes:
- **Collapsible filters** on Library list (below `md` breakpoint)
- **Card layouts** replacing tables on mobile (Library list, Bulk Add discovery grid, Series list)
- **Scanner-first** on mobile (full-width primary button above text input)

## Bookshelf — MAUI Android companion

Native Android app for the "phone in hand in a bookshop" use case. Read-only against the Bookcase catalog; offline-capable so signal-free bookshops still work.

**Project layout:**
- `BookTracker.Mobile/` (net10.0-android) — MAUI host. **Shell + bottom TabBar** (see `docs/BOOKSHELF-UI-REDESIGN.md`). Three tabs: **Find** (`FindPage` — debounced owned-library search of authors + works with an All/Authors/Works scope segment, ISBN auto-detect → result, and an inline ZXing scanner), **Wishlist** (`WishlistPage` — Priority/Author/Series sort with High/Medium/Low group headers), **Gaps** (`SeriesGapsPage` — per-series progress bar + missing-volume pills). Pushed pages: `ResultPage` ("do I own this?" answer for a scanned/typed ISBN; when the cache misses and the phone is online it asks `GET /api/online/isbn/{isbn}`, answers at work level, and loads the work's other editions through `GET /api/online/work-editions`) and `AuthorWorksPage` (owned works by an author; online it adds the author's works the library does not own from `GET /api/online/author-works`, with an All / Missing only segment). `StatusSheetPage` is a modal (sign-in + sync state + cache stats), opened from the tappable sync chip in Find's banner; Wishlist and Gaps have a "Sync" toolbar item instead. `Services/SyncService` owns auth + catalog-sync state, shared by the chip, the sheet, and auto-sync-on-launch (`AppShell`). `Theming/` holds the token bridge (`ThemeColors` — `SetThemeColor` → `SetAppThemeColor`), `TablerIcons`, shared cover loading (`Covers`), and the reduced-motion-aware entrance layer (`Motion`). Auth via MSAL public-client OIDC against the same Entra app as Bookcase's Easy Auth.
- `BookTracker.Mobile.Cache/` (pure net10.0) — sqlite-net-pcl-backed `CatalogCache`. Implements `ICatalogCache.PopulateAsync` (full reset) and `ApplyDeltaAsync` (delta merge preserving cover paths when CoverUrl is unchanged) and `WipeAsync` (every row of every table, wishlist and meta included, in one transaction, plus the cached cover files; the status sheet's Reset local cache calls it through `SyncService.ResetCacheAsync`, which also reloads the in-memory meta so the next sync is a full `PopulateAsync`). Tables: books, book_isbns, book_editions, book_works, authors, series, meta, wishlist_items, wishlist_item_isbns, wishlist_bought_local. Init-time backfill UPDATE handles schema-evolution gaps (sqlite-net-pcl ALTERs but doesn't populate new columns on existing rows). Also hosts `Presentation/`: the Bookshelf pages' pure presentation helpers (ISBN input, book meta line, edition format names, gap pill captions, wishlist sorts, sync-age label, `OnlineResultFormatter` for the online ISBN answer, `AuthorWorksMerger` for the merge of owned and online works, `WorkEditionsOrdering` for the other-editions list), kept here rather than in the `net10.0-android` pages so `BookTracker.Mobile.Cache.Tests` covers them.

**Catalog refresh flow:**
1. First load → no stored watermark → full `PopulateAsync`.
2. Subsequent loads → stored watermark sent as `?since=<ISO 8601 UTC>` → `ApplyDeltaAsync` (Books upsert, ISBN/Edition/Work join rows wipe-and-rewrite per Book, Authors+Series fully rewritten, DeletedIds tombstones drop rows).
3. Server `Version` mismatch (deploy changed projection shape) → fall back to full `PopulateAsync` regardless of watermark.

**Cover thumbnails** download on first display via `EnsureCoverCachedAsync`, resized to 200px long-edge JPEG via SkiaSharp, stored at `<db-dir>/covers/{bookId}.jpg`. Survives `ApplyDeltaAsync` when CoverUrl is unchanged (the delta sync's main bandwidth win — no re-downloads on refresh).

**Sharing the DTO contract:** `BookTracker.Shared.Catalog` holds the `CatalogSnapshot` / `BookSnapshot` / `EditionSnapshot` / `WorkSnapshot` / `AuthorSnapshot` / `SeriesSnapshot` records. Web projects them server-side; Mobile deserialises the same wire shape. The PWA `/bookshop` page's IndexedDB cache uses the same DTOs via the JSON response.

**Visual differentiation:** Bookshelf's launcher icon uses the in-app palette (espresso `#3E2723` background, brass `#A67B3A` spine, parchment text lines) — distinct from Bookcase PWA's Material-You purple. See `docs/STYLE-GUIDE.md` §Known inconsistencies for the Bookcase-side resolution still pending.

## Testing

xUnit + NSubstitute. Tests cover ViewModels and services — business logic that can break silently. Pure markup/CSS changes don't need tests.

**Real SQL Server, not InMemory.** Tests run against an MSSQL Testcontainer (one container per process; `SqlServerContainer` is the singleton). `TestDbContextFactory` wraps each instantiation with a Respawn-based wipe + reseed (~50-150ms) so each `new TestDbContextFactory()` is a clean state. EF InMemory is not used: its lax LINQ-to-SQL translation lets real bugs through — `?since=` translation, query-filter semantics with `Include`, value converter behaviour on read.

The mobile cache tests (`BookTracker.Mobile.Cache.Tests`) run against real SQLite files (one temp-file per test, GUID-named) — same rationale: in-memory shortcuts hid the schema-evolution gotcha (sqlite-net-pcl's `ALTER ADD COLUMN` doesn't backfill existing rows).

CI runs `dotnet test` on all PRs to main. Playwright E2E lives in `BookTracker.Tests/E2E/` but requires `ms-playwright` browsers installed locally to run outside CI; it's gated by a `Category=E2E` xUnit trait.

## Audit skills

A family of read-only Claude Code skills that flag patterns of interest in specific domains (`security-audit`, `scale-audit`, with `a11y-audit` + `codehealth-audit` planned). Each one is **static-pattern analysis, not runtime measurement** — for runtime metrics see the App Insights queries in [the cold-start perf-investigation blog post](blog/2026-05-08-01-i-blamed-the-cold-start-the-trace-disagreed.md). The audit catches "this pattern *might* bite at scale"; App Insights catches "this pattern *is* biting now." Full doc + skill list: [`docs/audit-skills.md`](docs/audit-skills.md). Project-level rule overrides live at `audit-rules/<name>.md`; per-run reports land in `audits/` (gitignored).

## Configuration

| Setting | Source | Purpose |
|---------|--------|---------|
| `ConnectionStrings:DefaultConnection` | appsettings / Azure config | SQL Server connection (AAD via managed identity in Azure). In Azure: **slot-sticky**; prod slot reads `booktracker`, staging slot reads `booktracker-staging`, and a slot swap does not move the CS — see `infra/README.md`. |
| `AI:DefaultProvider` | Azure App Setting | `Anthropic`, `MicrosoftFoundry`, or `AzureOpenAI` |
| `AI:Anthropic:ApiKey` | Key Vault ref (prod) / appsettings (dev) | Anthropic API key |
| `AI:Anthropic:FastModel` | appsettings (default: SDK constant) | Model for fast AI ops |
| `AI:Anthropic:DeepModel` | appsettings (default: SDK constant) | Model for deep analysis |
| `AI:MicrosoftFoundry:Endpoint` | _(not set in prod — provider deferred)_ | Microsoft Foundry endpoint URL |
| `AI:MicrosoftFoundry:ApiKey` | _(not set in prod — provider deferred)_ | Microsoft Foundry key |
| `AI:MicrosoftFoundry:FastDeployment` | _(not set in prod — provider deferred)_ | Deployment for fast ops |
| `AI:MicrosoftFoundry:DeepDeployment` | _(not set in prod — provider deferred)_ | Deployment for deep analysis |
| `AI:AzureOpenAI:Endpoint` | Bicep output | Azure OpenAI endpoint URL |
| `AI:AzureOpenAI:ApiKey` | Key Vault ref (written by Bicep via `listKeys()`) | Azure OpenAI key |
| `AI:AzureOpenAI:Deployment` | Bicep output | GPT-4o deployment name |
| `AI:Prices` | appsettings (see `appsettings.Example.json`) | US dollars per million tokens per model (`InputPerMillion` / `OutputPerMillion`), keyed by the model id (Anthropic) or deployment name (Azure OpenAI, Foundry) the usage rows carry; prices the `/assistant` usage line |
| `Trove:ApiKey` | Key Vault ref (prod) / appsettings (dev) | National Library of Australia API key — optional third-line ISBN lookup provider |

In prod, secret App Settings resolve via `@Microsoft.KeyVault(SecretUri=…)` references — the App Service's managed identity has `Key Vault Secrets User` on the vault. `deploy.ps1` writes `AuthClientSecret` + optionally `AIAnthropicApiKey` and `TroveApiKey` to the vault; `ai-services.bicep` writes `AIAzureOpenAIApiKey` via `listKeys()` against the newly-created OpenAI account.

Dev config templates: `appsettings.Example.json`, `appsettings.Development.Example.json`. Copy and fill in secrets. Only configure providers you want to use — the toggle auto-detects available providers.

## Telemetry

Bookcase reports to Application Insights through `Microsoft.ApplicationInsights.AspNetCore` 3.x, which is an OpenTelemetry pipeline with the Azure Monitor exporter: `AddApplicationInsightsTelemetry()` in `ProgramSetup.cs` registers request, dependency and `ILogger` collection, and the connection string comes from `APPLICATIONINSIGHTS_CONNECTION_STRING` (set in `app-config.bicep`). Without a connection string (local dev, test hosts) `ProgramSetup.AddApplicationInsights` registers nothing, since the exporter refuses to start without one. `UserActivityProcessor` (`BookTracker.Web/Telemetry/`, a `BaseProcessor<Activity>` registered through `ConfigureOpenTelemetryTracerProvider`) tags each Activity with the Easy Auth user name as `enduser.id`, which Application Insights shows as the authenticated user id. The app registers no authentication handler and Easy Auth does not populate `HttpContext.User`, so the name comes from the `X-MS-CLIENT-PRINCIPAL-NAME` header Easy Auth injects (`User.Identity.Name` is the fallback). On the paths excluded from Easy Auth (`UserActivityProcessor.EasyAuthExcludedPaths`, mirrored from `publicPaths` in `app-config.bicep`) it stamps no `enduser.id`, because an anonymous caller could send that header itself. Server (request) Activities that lack `server.address` get it, and `url.scheme`, from the request's `Host` and scheme so the exporter can build a request URL with a host. It runs in `OnEnd` so it sees the finished request, including the host. `QueryRedactionProcessor`, registered the same way and before the exporter, replaces every query-string parameter value with `Redacted` in `url.query` and `url.full` (and the older `http.url` / `http.target`), keeping the parameter names, so a borrower's name, search text or an API key never reaches Application Insights; only `since` (the catalog-snapshot watermark) keeps its value.

## Infrastructure

- Docker Compose for local SQL Server 2022 Developer + Azurite (cover-storage blob emulator)
- GitHub Actions CI (build + test on PR), a Bookshelf compile check on PRs that touch it (`mobile-build.yml`), an on-demand Bookshelf APK build uploaded to a private container that Drew downloads from with his own Azure login (`bookshelf-apk.yml`), deploy-to-staging-slot, manual swap workflow, secret rotation (`rotate-easy-auth-secret.yml`), a gitleaks secret scan on PRs, pushes and weekly (`security-scan.yml`), and a push to `main` touching `blog/**` that pings the blog aggregator to re-sync (`notify-drew-blog.yml`)
- Dependabot for GitHub Actions, NuGet (EF Core grouped) and npm (html5-qrcode)
- Azure Bicep templates under `infra/`. SQL, Key Vault, and Azure OpenAI are reachable only via Private Endpoints; the cover-storage Blob account has public network access, with anonymous blob reads on its two cover containers and a private `bookshelf-builds` container; the App Service uses VNet integration + a peered eastus2 VNet to reach OpenAI. See `infra/README.md` for the full topology.
- **Slot-swap warmup** — `WEBSITE_SWAP_WARMUP_PING_PATH=/warmup` (set in `app-config.bicep`) makes Azure ping the dedicated `/warmup` endpoint during a slot swap, so the SQL pool + AAD token cold-start happens before promotion. Without the dedicated endpoint Azure would ping `/` which Easy Auth blocks (302 to login) and warm nothing.
- **Container start time limit** — `WEBSITES_CONTAINER_START_TIME_LIMIT=600` (Linux App Service default is 230s, too tight under cold AAD + CA-cert update). See the in-bicep comment for the timing breakdown.
- Migrations run at deploy time: `deploy.yml` builds an EF migration bundle and applies it to the staging database before the slot deploy, and `swap.yml` does the same for production before the swap. Migrate-on-startup is a Development-only convenience (`Program.cs` gates it on `IsDevelopment`), so a multi-instance deployment never races on the schema.

## Progressive Web App (PWA)

The app is installable on mobile (iOS Safari, Android Chrome) and desktop (Edge, Chrome) as a PWA — home-screen icon, standalone display (no browser chrome), theme-colour integration. Wired up in `App.razor` with a standard `manifest.webmanifest` + icons + apple-touch meta tags.

Interactive Server mode means the app needs a live SignalR connection to function — the service worker is there for asset caching (faster repeat loads), not offline use. Strategy is network-first with cache fallback for same-origin GETs; `/_blazor/*` passes through untouched. Cache version bumps on `service-worker.js` invalidate old caches cleanly.

Icons live under `wwwroot/icons/`; regenerate them from the script in `scripts/generate-pwa-icons.ps1` (System.Drawing-based so no external tools required). The SVG master is at `wwwroot/icons/icon.svg`.

## Key conventions

- **Branching**: never commit to main. Feature branches with `feat/`, `fix/`, `chore/`, `docs/`, `refactor/` prefixes. Squash-merge.
- **Planning**: every feature gets a plan first. PRs split by concern for medium+ complexity.
- **Performance target**: system must handle 3,000+ book copies.
- **Deployment safety**: migrations must retain data. Breaking changes need defaults.
- **Mobile priority**: every new feature should clarify if mobile+web or web-only.
