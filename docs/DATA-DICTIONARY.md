# Data dictionary

Semantic reference for the BookTracker catalogue. This document is the **interpretation layer** for the JSON snapshot consumed by the Claude Project "BookTracker Analysis" — it explains what every field *means*, what enum values *signify*, and which non-obvious mechanics (soft-delete, canonical-alias rollup, watermarks) shape the data you'll be looking at.

For the *shape* (how entities relate) see [`ARCHITECTURE.md`](../ARCHITECTURE.md) §Data model. For the curated genre taxonomy + provenance see [`GENRE-TAXONOMY.md`](GENRE-TAXONOMY.md). For the visual / palette system see [`STYLE-GUIDE.md`](STYLE-GUIDE.md).

---

## Conceptual layering — the four nouns

The model deliberately separates four concepts that other catalogues tend to conflate:

| Noun | Meaning | Example |
|------|---------|---------|
| **Work** | The abstract creative unit. A story, novel, play, poem. | *The Mist* (the Stephen King novella) |
| **Book** | The physical-object grouping. Contains one or more Works. | The volume titled *Skeleton Crew* (which contains *The Mist* + 21 other stories) |
| **Edition** | A specific printing of the Book. ISBN-keyed. | The 1985 Putnam hardcover *Skeleton Crew*, ISBN 0-399-13039-9 |
| **Copy** | The physical item you own. Condition-graded. | Drew's own slightly-foxed copy, acquired 2023-08, "Good" condition |

The same Work can appear inside multiple Books (a Christie short story reprinted across compendiums). Genres / authorship / first-publish-date live on the **Work**, not the Book — *Skeleton Crew* the volume is "horror" only because each contained story is. Reading state (Status, Rating, Notes, Tags) **and series membership** live on the **Book**, not the Work — you finished the volume, not the abstract concept of every story it contains, and it's the *book* that's installment N of a series.

Single-Work books (a novel, the common case) get a 1:1 Book↔Work created automatically by the Add page.

---

## Book

The physical-object grouping. Carries reading state + cover art + series membership + Editions + Copies + Tags.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Title` | string (≤300, required) | For single-Work books, mirrors the sole Work's title. For compendiums, this is the *volume* title — distinct from Work titles inside. |
| `Category` | enum `BookCategory` | `Fiction` / `NonFiction`. Display-level only — orthogonal to genre. |
| `Status` | enum `BookStatus` | `Unread` / `Reading` / `Read` / `Reference`. Default `Unread` (the entity, the Add form and Bulk Add all start there; `Book.Create` takes the status from the Add form, `Book.ChangeStatus` sets it from the Book Detail status chips, and the Library quick-set uses `Book.MarkRead` to set `Read`). `Reference` marks reference books (dictionaries, encyclopaedias, atlases), where read-state is meaningless. |
| `Rating` | int 0–5 | 0 = unrated, 1–5 = stars. |
| `Notes` | string (nullable, MAX) | Personal reading notes ("recommended by X, finished in two days, didn't love the ending"). High-signal for analysis but personal. |
| `Synopsis` | string? (≤4000) | Plain-text summary of the book as a whole (a collection's blurb). Trimmed; blank is stored as null. Book Detail shows it, and a single-Work book's Work synopsis beneath it. Not in the catalog snapshot. |
| `SynopsisSource` | enum `SynopsisSource` (int, default `None`) | Where `Synopsis` came from. `None` exactly when `Synopsis` is null. An editor save records `Manual` unless the text is unchanged, which keeps the source. |
| `DateAdded` | DateTime (UTC) | When the row was created. |
| `UpdatedAt` | DateTime (UTC, indexed, default `GETUTCDATE()`) | Auto-bumped by `BookUpdatedAtInterceptor` on **any** change to this Book OR any aggregate child (Edition, Copy, Loan, Work, WorkAuthor, Tag join). Drives delta-sync to Bookshelf. Value converter pins `Kind=Utc` on read. |
| `DeletedAt` | DateTime? (UTC, filtered index) | Soft-delete tombstone. Non-null = hidden from every normal query via a global EF `HasQueryFilter`. Husk survives only so the catalog snapshot emits the Id in `deletedIds[]` for Bookshelf to drop locally. Aggregate children (Editions / Copies / joins) are *hard*-removed at delete time. The JSON snapshot **excludes** soft-deleted rows. |
| `DefaultCoverArtUrl` | string? (≤500) | Falls back to the first Edition's `CoverUrl` for display when not set. |
| `SeriesId` | int? (FK) | Optional link to a `Series` — the book is installment N of a publication series. Null = standalone. Set-null on Series delete. Series membership is a **per-Book** concept. |
| `SeriesOrder` | int? | Position in the Series (1-based). Floored from a non-integer display order for sort + gap detection. |
| `SeriesOrderDisplay` | string? (≤50) | Human-facing order label overriding `SeriesOrder` when the position isn't a plain integer ("4.5" interquel *Edgedancer*, "1A" hierarchical). Null for ordinary integer orders. |
| `Editions` | List | 1-to-many. Most books have one Edition. |
| `Works` | List | M:N via join table `BookWork`. |
| `Tags` | List | M:N via join table `BookTag`. |

### Reading-state vocabulary

`Status` is read-state-of-the-volume. There's no per-Work read-state — a half-finished compendium doesn't track *which* stories you've read. If you need finer granularity, today's stopgap is Notes.

### Enums

```
BookStatus    = { Unread, Reading, Read, Reference }   ← default: Unread
BookCategory  = { Fiction, NonFiction }                ← default: Fiction
SynopsisSource = { None, OpenLibrary, GoogleBooks, Trove, Ai, Manual }  ← default: None (shared with Work)
```

---

## Work

The abstract creative unit. Authorship + subtitle + genres live here. (Series membership does **not** — it's a per-Book concept; see the Book table above.)

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Title` | string (≤300, required) | The story / novel / play title. |
| `Subtitle` | string? (≤300) | The Work's subtitle. Edition numbers belong on `Edition.EditionNumber`, not here. |
| `FirstPublishedDate` | DateOnly? | The Work's first-publish date (distinct from any Edition's `DatePrinted` — *Hamlet* was first published c. 1603 regardless of when the paperback in your hand was printed). |
| `FirstPublishedDatePrecision` | enum `DatePrecision` | `Day` / `Month` / `Year`. Old works often only have a year. |
| `Synopsis` | string? (≤4000) | Plain-text summary of the Work. Same rules as `Book.Synopsis`; shown with its Work on Book Detail. Not in the catalog snapshot. |
| `SynopsisSource` | enum `SynopsisSource` (int, default `None`) | Where `Synopsis` came from; see `Book.SynopsisSource`. |
| `WorkAuthors` | List | M:N via explicit `WorkAuthor` join with `Order` field — canonical read source for ordered display ("Preston & Child"). |
| `Authors` | List (skip-nav) | M:N convenience navigation through `WorkAuthor`. **Does not preserve Order** — use `WorkAuthors` for display, this for set-membership semantics. |
| `Genres` | List | M:N via `GenreWork`. |
| `Books` | List | M:N via `BookWork`. |

### Multi-author works

Co-authored works (Preston & Child writing *Relic*) use `WorkAuthor` rows with `Order` = 0 for lead, 1+ for additional authors. Display surfaces (Library, search) join in order; aggregations join through skip-navigation.

### Contributor roles

`WorkAuthor` carries a `Role` (enum `AuthorRole` in `BookTracker.Data/Models/WorkAuthor.cs`: Author / Editor / Translator / Illustrator / …). Editors of edited references (Oxford Companion to X, encyclopaedias, anthologies, many cookbooks) are credited as `Editor`, so they don't conflate with the genuine author rollup; "lead author" means the first `Author`-role contributor by `Order`.

---

## Author

People (and, accidentally, the occasional institution) credited on Works. Self-referential for pen-name aliases.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤200, **unique**, required) | Human-readable name as published. |
| `CanonicalAuthorId` | int? (self-FK) | **Null = canonical** (Stephen King). **Non-null = alias** pointing at the canonical (Richard Bachman → Stephen King). |
| `Aliases` | List | Inverse of `CanonicalAuthorId` — pen names that resolve to this Author. |
| `Works` | List (skip-nav) | M:N through `WorkAuthor` — works where this specific Author entity is credited (a Bachman novel's WorkAuthor is Bachman, not King). |
| `WorkAuthors` | List | Explicit join collection — useful when `Order` matters. |

### Canonical-alias rollup mechanic

This is the central semantic trick. A Work always points at the **specific** Author entity used at publication — a Bachman novel is *displayed* as "by Richard Bachman" because that's how it shipped. But aggregations (top-authors-by-count, author-page detail, etc.) group by `CanonicalAuthorId ?? Id`, so all Bachman titles roll up under King's tally. The `/authors` page manages this graph; find-or-create on save is auto (typing a fresh name silently creates a canonical Author).

### Corporate / institutional "authors"

The `Author` table is name-keyed and accepts anything. Encyclopaedias and reference works credited to "Encyclopaedia Britannica" or "Oxford University Press" land here as rows with no `CanonicalAuthorId` (no pen-name aliases for an institution) and look semantically odd. Minor wart. See TODO #51.

---

## Edition

A specific printing of a Book. ISBN-keyed.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `BookId` | int (FK) | Cascade-delete on Book removal. |
| `Isbn` | string? (≤20) | **Nullable + filtered unique** (`WHERE Isbn IS NOT NULL`). Pre-1974 books predate ISBN; arbitrarily many null-ISBN editions can coexist without index collision. |
| `Format` | enum `BookFormat` | See below. Default `TradePaperback`. |
| `DatePrinted` | DateOnly? | When this *specific printing* was published — not the Work's first-publish date. |
| `DatePrintedPrecision` | enum `DatePrecision` | Old prints often only give a year. |
| `EditionNumber` | int? | Edition number ("3rd ed.") — matters most for reference works (DSM-IV vs DSM-V; *Joy of Cooking 1975 vs 2019*). Null when not stated. |
| `CoverUrl` | string? (≤500) | URL into Azure Blob Storage `book-covers` container once mirrored; an upstream URL until `CoverMirrorBackgroundService` mirrors it. |
| `IsUserSupplied` | bool (default false) | True = the cover is a photo Drew uploaded (typically because no online cover existed for a rare/old edition). Used to (a) flag with a "your photo" badge in display surfaces, (b) skip re-mirror passes that re-fetch upstream URLs. |
| `PublisherId` | int? (FK) | Optional. Delete-restricted (Publisher can't be deleted while Editions reference it). |
| `Copies` | List | 1-to-many. Cascade-delete on Edition removal. |

### Enums

```
BookFormat    = { Hardcover, TradePaperback, MassMarketPaperback, LargePrint }  ← default: TradePaperback
DatePrecision = { Day, Month, Year }                                              ← default: Day
```

### What `Edition` does *not* capture

- **Box-set membership** — multi-volume sets (Britannica's 24 volumes) are modelled today as a `Series(SeriesType=Series, ExpectedCount=24)` of single-Work Books, not as a first-class "Set" concept.

---

## Copy

The physical item Drew owns. Multi-copy support exists (a book given as a gift you also kept) but most Editions have exactly one Copy.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `EditionId` | int (FK) | Cascade-delete on Edition removal. |
| `Condition` | enum `BookCondition` | Standard used-book grading. Default `Good`. |
| `DateAcquired` | DateTime? | When this physical copy came into the collection. |
| `Notes` | string? | Per-copy notes (provenance, defects, "signed by author"). |
| `Loans` | List | 1-to-many. Every time this copy was lent, open and returned. Cascade-delete on Copy removal. |

### Enums

```
BookCondition = { AsNew, Fine, VeryGood, Good, Fair, Poor }  ← default: Good
```

---

## Loan

A Copy lent to someone. Part of the Book aggregate through Copy, so a lend or a return bumps `Book.UpdatedAt`. Created only through `Copy.LendTo` and closed through `Copy.MarkReturned`; returned loans stay as history.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `CopyId` | int (FK, required) | Cascade-delete on Copy removal. **Filtered unique** (`WHERE ReturnedOn IS NULL`): at most one open loan per copy. |
| `BorrowerName` | string (≤200, required) | Free text, trimmed; not a link to any person record. |
| `LentOn` | DateOnly | The day the copy went out. |
| `DueOn` | DateOnly? | Expected return; never before `LentOn`. Null = no due date. Overdue from the day after (`LoanDates.IsOverdue`, dates in `Australia/Melbourne`). |
| `ReturnedOn` | DateOnly? | Null = the loan is open. Never before `LentOn`. |

A Book with an open loan on any copy cannot be deleted until the loan is returned.

---

## Series

A named grouping that Books belong to. Two flavours.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤300, **unique**, required) | Series name as recognised by the user. |
| `Author` | string? (≤200) | **Display-only string.** *Not* a FK — Series names with multiple credited authors (collaborations / shared universes) can list whatever's useful for display without forcing a single Author row. |
| `Type` | enum `SeriesType` | `Series` = numbered (Ender's Game, Stormlight); `Collection` = loose grouping (Discworld, Hercule Poirot). |
| `ExpectedCount` | int? | For numbered series — the total volumes. Null for Collections / unknown / open-ended. Drives series-gaps detection ("you have 1, 2, 3, 5 — missing 4"). |
| `Description` | string? | Free text. |
| `Books` | List | 1-to-many. Inverse of `Book.SeriesId`. |

### Series membership is per-Book

The Book is installment N of a publication series — whether it holds a single Work or a whole short-story collection. A single-Work novel and a multi-Work compendium both sit in the series as **one** installment; the constituent Works carry no series of their own (a series of short-story-collection books is unmanageable at Work grain). The corner case: a Christie Poirot story that also appears in a Christie *collection* — the story is a Work inside two Books, and it's each **Book** that's the series member, not the Work. A richer "series of books vs series of works/stories" model (they answer different reader questions) is the multi-series rework, TODO #13.

---

## Genre

Hierarchical taxonomy. See [`GENRE-TAXONOMY.md`](GENRE-TAXONOMY.md) for the full tree + provenance.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤100, **unique**, required) | |
| `ParentGenreId` | int? (self-FK) | Null for top-level. Delete-restricted (can't drop a parent while children exist). |
| `Children` | List | Inverse navigation. |
| `Works` | List | M:N via `GenreWork`. |

### Selection semantics

Selecting a sub-genre on the Add / Edit page **auto-selects its parent** — a Work tagged "Cthulhu Mythos" is also tagged "Horror" implicitly via the join. Aggregations should respect this when filtering.

---

## Tag

Free-form labels on Books (not Works). Distinct from Genre — tags are user-defined, flat, and applied at the volume level.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤100, **unique**, required) | |
| `Books` | List | M:N via `BookTag`. |

Seeded rows:

| Id | Name | Purpose |
|----|------|---------|
| 1 | `follow-up` | Flag books needing later attention. |
| 2 | `format:graphic-novel` | Format indicator — graphic novels are a format, not a genre. |
| 3 | `format:short-stories` | Format indicator — short-story collections are a format, not a genre. |
| 4 | `format:reference` | Reference works (dictionaries, encyclopaedias, atlases, field guides). Signals `Status` is semantically irrelevant — reporting should exclude from "unread queue" counts. |
| 5 | `format:notebook` | Primary-source notebooks / journals / lecture notes (e.g. Darwin's *Beagle* journal, Einstein's lectures). Genre carries the *subject*; this tag carries the *form*. |
| 6 | `format:script` | Published play / screenplay / teleplay scripts. Applied to Books whose Works carry the Performing Arts genre. |
| 7 | `format:textbook` | Academic / instructional volumes — CS manuals, anatomy texts, learn-to-play. Distinguishes textbook treatment from popular treatment of the same topic. |
| 8 | `format:illustrated` | Significant illustration content beyond decorative covers — Horrible Histories, illustrated children's reference, illustrated atlases. |

Tag ID 9 is reserved for the `shelf:*` work (TODO #9) — start that block from ID 9 or later.

### Tag conventions

Two prefix conventions are reserved by convention (not enforced by constraint):

- **`format:*`** — physical-or-structural format indicators that aren't genres. Currently `format:graphic-novel`, `format:short-stories`, `format:reference`, `format:notebook`, `format:script`, `format:textbook`, `format:illustrated`. Applied at the Book level even though the constituent Works carry the *thematic* genres (e.g. a Christie short-story compendium has `format:short-stories` on the Book + `Mystery` genre on each Work). Tags within this convention are **additive** — a Book may carry multiple `format:*` tags where applicable (e.g. an illustrated atlas = `format:reference` + `format:illustrated`).
- **`shelf:*`** — physical-shelf membership, reserved for the shelf-organisation work (TODO #9; no rows yet). The convention is exactly one `shelf:*` tag per Book (convention, not constraint).

Any other tag is free-form user attention markers (e.g. `follow-up`).

---

## Publisher

Imprint / publishing house. Optional FK target from Edition.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤200, **unique**, required) | |
| `Editions` | List | 1-to-many. Restrict-delete (Publisher can't be deleted while Editions reference it). |

---

## WishlistItem

Books Drew wants to acquire. Separate entity (not a Book with a Status enum value) because wishlist rows often lack the full metadata of a captured book.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Title` | string (≤300, required) | |
| `Author` | string (≤200, required) | Free-text — not a FK to Author. |
| `Priority` | enum `WishlistPriority` | `Low` / `Medium` / `High`. Default `Medium`. |
| `Price` | decimal? (10,2) | Optional expected price. |
| `DateAdded` | DateTime | |
| `Isbn` | string? (≤20, indexed) | For in-store ISBN-scan lookup. |
| `SeriesId` | int? (FK) | Optional link to a known Series. Set-null on Series delete. |
| `SeriesOrder` | int? | Position in the series this item would fill. |

### Enums

```
WishlistPriority = { Low, Medium, High }  ← default: Medium
```

---

## MaintenanceLog

Marker rows for one-shot data operations that should run at most once per deployment (typically a hosted startup task that backfills data after a schema/semantic change).

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Name` | string (≤200, **unique**, required) | Operation identifier (e.g. `BackfillEditionFormats-v1`). Duplicate startup is a no-op. |
| `CompletedAt` | DateTime | |
| `Notes` | string? (≤2000) | |

Not typically interesting for analysis — included for completeness.

---

## AiUsage

One row per successful AI call, written by the providers after the answer is in hand. The cost summary on `/assistant` is computed from these rows and the prices in `AI:Prices`, so a price change re-prices the history.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `OccurredAt` | DateTime (UTC, indexed) | When the call completed. The summary splits rows at the start of the current UTC month. |
| `Provider` | string (≤40, required) | `Anthropic` / `MicrosoftFoundry` / `AzureOpenAI` — the `AIProvider` enum name, stored as text. |
| `Model` | string (≤100, required) | The model id for Anthropic; the deployment name for Azure OpenAI and Microsoft Foundry. Prices are keyed by this value. |
| `Operation` | string (≤60, required) | `SuggestGenres` / `SuggestCollections` / `SuggestShoppingList` / `AssessBook` / `ExtractIsbn`. |
| `InputTokens` | int | As reported by the provider. |
| `OutputTokens` | int | As reported by the provider. |

No relation to any aggregate; not in the JSON snapshot. A usage row never bumps `Book.UpdatedAt`.

---

## TidyRun

One pass of the AI tidy-up over the library for one kind of proposal.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `Kind` | enum `TidyProposalKind` | The kind of proposal the run makes (see `TidyProposal`). |
| `StartedAt` | DateTime (UTC, indexed) | |
| `FinishedAt` | DateTime? (UTC) | Null while the run is going. |
| `DollarLimit` | decimal (10,2), nullable | The most the run may spend, US dollars; null when the run has no dollar limit and goes on to its book limit. |
| `BookLimit` | int | The most books the run may examine. |
| `BooksExamined` | int | |
| `SpentUsd` | decimal (12,6) | US dollars spent; six places because one call costs fractions of a cent. |
| `State` | enum `TidyRunState` | `Running` / `Finished` / `Stopped` / `Failed`. |
| `StopReason` | string? (≤500) | Why the run stopped or failed. |

No relation to any aggregate; not in the JSON snapshot. Never bumps `Book.UpdatedAt`.

---

## TidyRunExaminedBook

One book a tidy-up run has examined, so a run picked up again skips exactly the books it has already examined.

| Field | Type | Notes |
|-------|------|-------|
| `TidyRunId` | int (PK, FK → TidyRun) | Cascade on delete. |
| `BookId` | int (PK) | No FK to `Book`, so the row outlives a deleted book. |

No relation to any aggregate; not in the JSON snapshot. Never bumps `Book.UpdatedAt`.

---

## TidyProposal

One change the AI tidy-up suggests, waiting for a yes or no on `/tidy`.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `RunId` | int (FK → TidyRun) | Required. Restrict on delete: a run cannot be deleted while it has proposals. |
| `Kind` | enum `TidyProposalKind` | `BookGenres` / `GenreMerge` / `GenreRename` / `MissingWorks` / `Cover` / `WorkSynopsisLookup` / `WorkSynopsisTidy` / `WorkSynopsisSuggest` / `BookSynopsisSuggest` / `AuthorGenreSpread`. |
| `SubjectKey` | string (≤100, required) | What the proposal changes, as `type:id` (`book:12`, `genre:4`). |
| `SubjectLabel` | string (≤300, required) | The subject as the reviewer sees it (a book title, a genre name). |
| `CurrentValue` | string (≤2000) | The subject as it stands, display text; empty when there is nothing yet. |
| `ProposedValue` | string (≤2000, required) | The suggested value, display text. |
| `Payload` | string (MAX, required) | JSON for the kind's applier. |
| `Reason` | string (≤500, required) | One line. |
| `Confidence` | int 0–100 | How sure the model was. |
| `State` | enum `TidyProposalState` | `Waiting` / `Accepted` / `Rejected`. |
| `CreatedAt` | DateTime (UTC) | |
| `DecidedAt` | DateTime? (UTC) | When accepted or rejected. |
| `Fingerprint` | char(64) | Hex SHA-256 of kind, subject key and payload. Unique per `Kind`, so a suggestion is recorded once whatever became of it. |

At most one `Waiting` proposal per `Kind` and `SubjectKey` (filtered unique index). No relation to any aggregate; not in the JSON snapshot. Never bumps `Book.UpdatedAt`.

---

## CoverImageHash

The SHA-256 of an edition's cover image as the cover tidy-up last downloaded it, so a provider placeholder is caught by its content after the cover mirror has copied it to a per-edition blob.

| Field | Type | Notes |
|-------|------|-------|
| `EditionId` | int (PK) | Not generated. No FK to `Edition`; rows of a gone edition, or of a soft-deleted book's edition, are swept when a cover tidy-up run starts. |
| `Url` | string (≤500, required) | The cover URL the image was downloaded from. The hash counts only while the edition still has this URL. |
| `Sha256` | char(64) (indexed) | Upper-case hex SHA-256 of the downloaded bytes. |

Overwritten each time the edition's cover is downloaded. No relation to any aggregate; not in the JSON snapshot. Never bumps `Book.UpdatedAt`.

---

## IgnoredDuplicate

User-dismissed duplicate-candidate pairs so `/duplicates` doesn't keep resurfacing false positives.

| Field | Type | Notes |
|-------|------|-------|
| `Id` | int (PK) | |
| `EntityType` | enum `DuplicateEntityType` | `Author` / `Work` / `Book` / `Edition`. Polymorphic — no FK to the referenced entity. |
| `LowerId` | int | The smaller of the pair's two IDs. |
| `HigherId` | int | The larger. Normalised so (A,B) and (B,A) hit the same row. |
| `DismissedAt` | DateTime | |
| `Note` | string? (≤1000) | |

Stale rows (where either side no longer exists) are deleted lazily by the `SweepOrphanedDismissals` command, which the `/duplicates` page dispatches on every load.

---

## Join tables (shape-only)

These exist as conventional EF M:N joins — no extra fields. The JSON snapshot resolves M:N relationships into nested arrays so you don't see them as separate top-level lists.

- `BookWork` — `(BookId, WorkId)`
- `BookTag` — `(BookId, TagId)`
- `GenreWork` — `(GenreId, WorkId)`
- `WorkAuthor` — `(WorkId, AuthorId, Order, Role)` — **carries `Order` and `Role` fields**, distinct from the others

---

## Mechanics worth remembering when reasoning about the data

1. **Soft-delete is one-way at the husk level.** Deleting a Book leaves a tombstone row with `DeletedAt` set; Editions / Copies / joins under it are *hard*-removed. The JSON snapshot excludes tombstoned rows entirely — analysis sees only live data.

2. **`UpdatedAt` is aggregate-watermarked.** Editing an Edition or adding a Tag bumps the parent Book's `UpdatedAt`. Don't use it as a "Book row last edited" signal — it's "anything in the Book aggregate last touched."

3. **Author rollup is opt-in.** Joining Work → Author gets you the as-published name. Joining through `CanonicalAuthorId ?? Id` gets you the rolled-up identity. Pick one consciously per query.

4. **Genres are hierarchical and auto-cascading on selection** — a Work tagged "Urban Fantasy" should also have "Fantasy" in its genres set. If the data doesn't show that, it's a capture-time bug, not a model feature.

5. **`Edition.Isbn` uniqueness is filtered** — count distinct ISBNs only over `WHERE Isbn IS NOT NULL`, otherwise you'll over-count the null bucket.

6. **Read-state is meaningless for reference books.** They carry `Status = Reference` and/or the `format:reference` tag; don't infer "Drew hasn't read this dictionary" from their status.

7. **`Series.Author` is a string, not a FK.** Don't try to join it to the Author table — it's display-only.

8. **`WishlistItem.Author` is also a string, not a FK** — same reason. Wishlist rows are looser than captured Books and may predate canonical Author rows.

---

## Known gaps from capture experience

Tracked in [`TODO.md`](../TODO.md):

- **#51 — Reference book capture nuances:** multi-volume sets as a first-class concept, corporate-author handling.
- **#13 — Multi-series membership + the series-of-books-vs-works remodel:** a Book can't currently belong to more than one series/collection (a Discworld book in both "Discworld" and "Discworld: City Watch"), and a series is modelled only as a set of *books* — not the separate "set of works/stories regardless of print" question. Needs a design session, not just a schema bump.
- **#47 — eBook format:** `BookFormat` is physical-only; digital titles aren't modelled.

When proposing data changes during analysis, flag if the change would benefit from one of these schema gaps being closed first.
