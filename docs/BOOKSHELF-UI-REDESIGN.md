# Bookshelf (Mobile) — UI Design

**Audience:** Claude Code, working on Bookshelf's UI.
**Scope:** .NET MAUI, `net11.0-android` (Android only; layouts stay platform-agnostic). Offline-first against the local SQLite cache. Read-only app; mutations deep-link to Bookcase (one local-write exception is parked, see §10).

> **How to read this.** This is the design for Bookshelf's UI. Parts of it are built and parts are not; each section says plainly what the app does today (**Built today:**), and the code in `BookTracker.Mobile/` is the ground truth. §1 is the IA decision and its justification. §2 is the token set. §3 is the component kit. §4–§8 are per-surface specs with states and data sources. §9 is motion. §10 is open/parked items.

---

## 1. Locked decisions & IA

### 1.1 Navigation model

Navigation is a **`Shell` with a bottom `TabBar`**, not a `NavigationPage` hub-and-spoke.

**Justification:** the four in-shop tasks are *co-equal and rapidly interleaved against a single physical book* — scan it, check the author's other works, check series gaps, check the want-list, all for the book in hand. Hub-and-spoke makes that loop an in→back→in→back dance. Bottom tabs make each task one tap with no back-stack churn, which is the ergonomic core of the in-shop moment.

**Tabs (3, co-equal):**

| Tab | Icon (Tabler) | Lands as | Covers |
|---|---|---|---|
| **Find** | `ti-search` | default tab | ISBN scan + author search + title search |
| **Wishlist** | `ti-star` | — | the wishlist |
| **Gaps** | `ti-books` | — | series gaps |

- **Do not land on a live camera.** Find opens to a search-ready surface; scanning is one tap from there.
- **Sync is not a tab.** It is an ambient header **chip** (age + entry point) plus a **status sheet** behind it (§8).
- **Gaps is the quiet tab** — kept separate for now, candidate for later deprecation (missing items increasingly flow to Wishlist). Keep it self-contained so removal is cheap.

**Built today:** as above. The tabs are Find (`FindPage`), Wishlist (`WishlistPage`) and Gaps (`SeriesGapsPage`).

### 1.2 Navigation mechanics under Shell

**Built today:** `AppShell.xaml` declares a `TabBar` with three `ShellContent` entries (routes `find`, `wishlist`, `gaps`) and sets the tab-bar colours as attributes on the `Shell` element: `HeaderL/D` background, `BrassTextL/D` for the active icon and title, `OnLeather` / `TextMutedD` for inactive. `AppShell.xaml.cs` takes the three tab pages from DI (they are singletons) and assigns each `ShellContent.Content` in code, because a `DataTemplate` `ContentTemplate` would construct the page without its dependencies; it also sets the tab icons in code as Tabler `FontImageSource`s (`TablerIcons.Search`, `Star`, `Books`).

There are no registered routes and no `GoToAsync`. Drill-downs push onto the active tab's stack with `Navigation.PushAsync` (the tab bar stays visible):

- Find → `ResultPage` (an ISBN typed and submitted, or a barcode scanned).
- Find → `AuthorWorksPage` (tap an author in results).

The status sheet is modal: `StatusSheetPage.OpenAsync` resolves it from DI and calls `Navigation.PushModalAsync`.

---

## 2. Design tokens

Pages use these tokens, not inline hex. All colour pairs resolve via `AppThemeBinding` (in XAML) or `ThemeColors.SetThemeColor` (in code-behind). Spacing rungs (4/6/8/12/14/16/20/24/32), 8 dp corner radius, and touch-target rungs (40/44/56 dp).

### 2.1 `Colors.xaml`

The design token set. `Resources/Styles/Colors.xaml` defines every token below except `CoverTileL/D` and `InfoTxL/D`, which are design-only and not in the file.

```xml
<?xml version="1.0" encoding="UTF-8" ?>
<ResourceDictionary xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                    xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">

  <!-- Mode-stable constants -->
  <Color x:Key="Brass">#A67B3A</Color>        <!-- scan button fill, accent borders -->
  <Color x:Key="InkOnBrass">#2C2416</Color>
  <Color x:Key="OnLeather">#FAF6EC</Color>
  <Color x:Key="ScanReticle">#4CAF50</Color>  <!-- do NOT brand-ify -->

  <!-- Surfaces -->
  <Color x:Key="PageBgL">#FAF6EC</Color>      <Color x:Key="PageBgD">#1F140F</Color>
  <Color x:Key="SurfaceL">#F2EADB</Color>     <Color x:Key="SurfaceD">#30211A</Color>
  <Color x:Key="HeaderL">#3E2723</Color>      <Color x:Key="HeaderD">#2A1A13</Color>
  <Color x:Key="InputBgL">#FAF6EC</Color>     <Color x:Key="InputBgD">#2A2018</Color>
  <Color x:Key="CoverTileL">#3E2723</Color>   <Color x:Key="CoverTileD">#1A130D</Color>  <!-- design only -->
  <Color x:Key="CoverMissL">#E2D8C4</Color>   <Color x:Key="CoverMissD">#1A130D</Color>

  <!-- Text -->
  <Color x:Key="TextL">#2C2416</Color>        <Color x:Key="TextD">#F2EADB</Color>
  <Color x:Key="TextMutedL">#6B5D4A</Color>   <Color x:Key="TextMutedD">#B9A98E</Color>

  <!-- Leather primary -->
  <Color x:Key="LeatherL">#6B2737</Color>     <Color x:Key="LeatherD">#8A3447</Color>

  <!-- Brass as text/icon (fill uses constant Brass) -->
  <Color x:Key="BrassTextL">#A67B3A</Color>   <Color x:Key="BrassTextD">#CDA256</Color>

  <!-- Tertiary / progress (green leather) -->
  <Color x:Key="GreenL">#3D5A3F</Color>       <Color x:Key="GreenD">#6E9270</Color>
  <Color x:Key="BarTrackL">#E2D8C4</Color>    <Color x:Key="BarTrackD">#3A2A20</Color>

  <!-- Borders -->
  <Color x:Key="BorderL">#A67B3A</Color>      <Color x:Key="BorderD">#4F3E30</Color>

  <!-- Found (success) card -->
  <Color x:Key="FoundBgL">#E8F5E9</Color>     <Color x:Key="FoundBgD">#1B3320</Color>
  <Color x:Key="FoundBorderL">#A3D9A5</Color> <Color x:Key="FoundBorderD">#356735</Color>

  <!-- Not-found / neutral card -->
  <Color x:Key="MissBgL">#F0EADF</Color>      <Color x:Key="MissBgD">#2A2018</Color>
  <Color x:Key="MissBorderL">#D8C9A8</Color>  <Color x:Key="MissBorderD">#4F3E30</Color>

  <!-- Status tags -->
  <Color x:Key="OwnedBgL">#DDEBD0</Color>     <Color x:Key="OwnedBgD">#243318</Color>
  <Color x:Key="OwnedTxL">#3B5A1E</Color>     <Color x:Key="OwnedTxD">#8DB36E</Color>
  <Color x:Key="MissTagBgL">#F5DAD5</Color>   <Color x:Key="MissTagBgD">#4A2620</Color>
  <Color x:Key="MissTagTxL">#9B3B2E</Color>   <Color x:Key="MissTagTxD">#D08577</Color>
  <Color x:Key="WarnBgL">#F5E6C8</Color>      <Color x:Key="WarnBgD">#3E2F12</Color>
  <Color x:Key="WarnTxL">#8A6510</Color>      <Color x:Key="WarnTxD">#D6A93F</Color>

  <!-- Sync states -->
  <Color x:Key="OnlineBgL">#E8F1E4</Color>    <Color x:Key="OnlineBgD">#1B3320</Color>
  <Color x:Key="OnlineTxL">#4F6B3D</Color>    <Color x:Key="OnlineTxD">#8DB36E</Color>
  <Color x:Key="InfoTxL">#3A6B7A</Color>      <Color x:Key="InfoTxD">#7FB3C0</Color>      <!-- design only -->
  <Color x:Key="ChipBgL">#EFE4CC</Color>      <Color x:Key="ChipBgD">#30211A</Color>
</ResourceDictionary>
```

### 2.2 `Styles.xaml` (key semantic styles)

**Built today:** `Resources/Styles/Styles.xaml` defines the four styles below (its `PrimaryButton` and `OutlinedButton` also set `FontSize` 16 and 14, and the OpenSans font: semibold bold for `PrimaryButton`, regular for `OutlinedButton`) plus `GapProgress` (the `ProgressBar` style `SeriesGapsPage` applies to each card's bar). Every implicit style in the file (buttons, entries, labels, pickers, the Shell nav and tab bars and the rest) resolves from the tokens above through `AppThemeBinding`; no template palette remains. The Shell nav bar (shown on the pushed Result and Author-works pages) is the Header pair with parchment (`OnLeather`) text, and the tab bar is the Header pair with brass selected and muted unselected tabs.

```xml
<Style x:Key="Page" TargetType="ContentPage">
  <Setter Property="BackgroundColor"
    Value="{AppThemeBinding Light={StaticResource PageBgL}, Dark={StaticResource PageBgD}}" />
</Style>

<!-- Primary CTA — leather brightens in dark, 56 dp -->
<Style x:Key="PrimaryButton" TargetType="Button">
  <Setter Property="BackgroundColor"
    Value="{AppThemeBinding Light={StaticResource LeatherL}, Dark={StaticResource LeatherD}}" />
  <Setter Property="TextColor" Value="{StaticResource OnLeather}" />
  <Setter Property="HeightRequest" Value="56" /><Setter Property="CornerRadius" Value="8" />
</Style>

<!-- Low-emphasis outlined — 44 dp -->
<Style x:Key="OutlinedButton" TargetType="Button">
  <Setter Property="BackgroundColor" Value="Transparent" />
  <Setter Property="BorderColor"
    Value="{AppThemeBinding Light={StaticResource BorderL}, Dark={StaticResource BorderD}}" />
  <Setter Property="BorderWidth" Value="1" />
  <Setter Property="TextColor"
    Value="{AppThemeBinding Light={StaticResource TextMutedL}, Dark={StaticResource TextMutedD}}" />
  <Setter Property="HeightRequest" Value="44" /><Setter Property="CornerRadius" Value="8" />
</Style>

<!-- Base card / passive panel -->
<Style x:Key="Card" TargetType="Border">
  <Setter Property="BackgroundColor"
    Value="{AppThemeBinding Light={StaticResource SurfaceL}, Dark={StaticResource SurfaceD}}" />
  <Setter Property="Stroke"
    Value="{AppThemeBinding Light={StaticResource BorderL}, Dark={StaticResource BorderD}}" />
  <Setter Property="StrokeThickness" Value="1" />
  <Setter Property="Padding" Value="12" />
  <Setter Property="StrokeShape" Value="RoundRectangle 8" />
</Style>
```

### 2.3 Type rungs (explicit `FontSize` per control)

24 page title · 18 result title · 16 standard button / card title (bold) · 15 panel / wishlist title · 14 body / outlined · 13 secondary · 12 microcopy / ISBN (Courier New) · 11 footnotes. Two weights only (Bold for titles & CTAs, Regular otherwise). Fonts are **OpenSans-Regular / OpenSans-Semibold** (registered in `MauiProgram.cs`, alongside the `Tabler` icon font).

### 2.4 Contrast caveats to verify on-device

- Dark mode: `BrassTextD #CDA256` and `TextMutedD #B9A98E` on `SurfaceD #30211A` land ~AA for UI/large; check at 13 px body. If thin, lighten the text rather than darkening the card.
- Never set body text in brass on parchment (fails). Brass is fill / border / icon / ink-on-brass-button only.

---

## 3. Component kit

The design is a kit of reusable `ContentView`s, each consuming §2 tokens only. **Built today:** `BookTracker.Mobile/Components/` holds eight `ContentView`s, `SyncChip`, `ScopeSegment`, `EmptyState`, `BookRow`, `AuthorRow`, `Badge`, `ResultCard` and `WorkEditionPanel`; `FindPage` uses the first six, `ResultPage` uses `ResultCard`, `WorkEditionPanel` and `Badge`, `AuthorWorksPage` uses `BookRow`, `Badge` and `EmptyState`, `WishlistPage` uses `SyncChip`, `BookRow`, `Badge` and `EmptyState`, and `SeriesGapsPage` uses `SyncChip`, `Badge` and `EmptyState`. The button and card entries exist as styles in `Resources/Styles/Styles.xaml` (`PrimaryButton`, `OutlinedButton`, `Card`); the rest are built per page, mostly in code-behind (the sort buttons in `WishlistPage`, the progress bars in `SeriesGapsPage`) and partly in page XAML (the online answer card in `ResultPage.xaml`). Extracting the rest of the kit is tracked in the backlog.

| Component | Design spec | Built today |
|---|---|---|
| `PrimaryButton` | Leather fill, parchment text, 56 dp. (e.g. "Open in app →", "Refresh now"). | Used by `ResultPage` and `StatusSheetPage`. |
| `OutlinedButton` | Transparent, brass border, muted text, 44 dp. (e.g. "Sign out"). | Used by `StatusSheetPage` (Close, Sign in / Sign out, Reset local cache). |
| `BookRow` | Cover tile (placeholder→async image) + title (14–15 bold) + optional author/meta + trailing slot (tag / chevron / action). Used in Recent, search Works, Wishlist, Author-works. | `Components/BookRow` on Find's Works group: a 56×84 cover slot (the `ti-book` glyph, then the async image), title 15 bold, an optional meta line and an optional trailing view (an Owned `Badge` on Find); `Tapped` fires on the row, and on Find it opens `ResultPage` for the book. `AuthorWorksPage` uses it for every row (an Owned `Badge` trailing on owned rows, none on not-owned rows); `WishlistPage` uses it for every row: the item's author as the meta line, the priority and series `Badge`s under it, a Bought button trailing, and the cover streamed from the item's URL into the slot (`LoadCoverUrlAsync`; the `ti-book` glyph stays when there is no URL or the fetch fails). |
| `ResultCard` | Variants: **Found** (FoundBg/Border, "In your library" pill) and **NotFound** (MissBg/Border, red text pill, no red fill). Cover 64×96, title 18 bold, authors, `★★★★☆ · Read`, mono ISBN. | `Components/ResultCard` on `ResultPage` (`ShowFound` / `ShowNotFound`). Found: FoundBg/FoundBorder, a 64×96 cover (the `ti-book` glyph, then the async image), title 18 bold, authors, stars · status, the mono ISBN (hidden when the book has none) and an "In your library" `Badge`. NotFound: MissBg/MissBorder, a "Not in your library" MissTag text pill, "You don't own this work in any edition.", the mono ISBN and a brass "Add to wishlist" `Badge` with a `ti-star` glyph that is inert (disabled, described to screen readers as not available yet). `OnlineFrame` is still hand-built in `ResultPage.xaml` (§4.3): a headline, the provider's cover (64×96) or the `ti-book` placeholder, a note, a `WorkEditionPanel`, the other-editions row, and Open in app / Sync / Add in app buttons shown by state. |
| `WorkEditionPanel` | Card-styled list: header "You own this work as", checked edition rows. The "Other editions of this work" row belongs to the online answer card, not to this panel (§4.3). | `Components/WorkEditionPanel`: a `Card` headed "You own this work as", one row per owned edition with a `ti-check` glyph, the format (plus the ordinal edition when there is one), the mono ISBN and a 40×60 cover slot (the edition's own cover URL, fetched on each render with no disk cache). The Found card shows it whenever the book has at least one edition, and `OnlineFrame` shows it for the owned Book. "Works in this book" (only for a multi-Work book) is a plain list under the Found card, and the "Other editions of this work" row stays on `OnlineFrame` (§4.3). |
| `Badge` | Pill. Variants: priority **High** (MissTag pair), **Medium** (Warn pair), **Low** (Owned pair); **Series `#N`** (Surface bg, brass border, brass text); **Owned/Missing** tags; **Wishlist** (brass fill, ink). | `Components/Badge` is a pill from a colour-token pair, with an optional leading glyph. Wishlist rows build it for the priority pills (High/Medium/Low pairs) and a series `#N` pill (ChipBg + brass text, no border). Factory variants: Owned (the Owned pair, on Find's Work rows and, as "In your library", on the Found `ResultCard`), a MissTag text pill (the NotFound `ResultCard`) a brass-fill pill with ink text (the inert "Add to wishlist" button on the NotFound `ResultCard`) and a leather-fill pill with parchment text (`Badge.Leather`, the missing-volume pills on Gaps). |
| `SyncChip` | Header-right pill. States: **synced Xh ago** (ChipBg/muted, `ti-refresh`) and **offline** (MissTag pair, `ti-wifi-off`). Tappable → status sheet. Icon spins while syncing. | `Components/SyncChip`, on Find, Wishlist and Gaps: a header pill, ChipBg with muted text and `ti-refresh` reading "synced {age}" online, MissTag pair with `ti-wifi-off` reading "offline" offline, inside a 44 dp touch target. Tappable → status sheet. The refresh icon spins while `SyncService.IsSyncing` (not under reduced motion). Find and Wishlist drive it from `SyncService`; Gaps, which depends only on the cache, drives it from the cache's last-synced stamp and `Connectivity`, and never shows the spin. |
| `ScopeSegment` | Segmented control. Container Surface + brass border; active segment leather + parchment; inactive muted. Used for Find scope (All/Authors/Works) and Author-works (All/Missing only). | `Components/ScopeSegment` on Find (All/Authors/Works): labels as input, Surface container with a brass border, active segment leather fill with `OnLeather` text, inactive muted, segments 44 dp tall. The Wishlist sort (Priority/Author/Series) is three buttons: active brass fill + ink, inactive Surface + muted text. `AuthorWorksPage` has an All / Missing only pair of the same shape as the Wishlist buttons, shown once the online list has arrived. |
| `ProgressBar` | Track `BarTrack`, fill green-leather. Used in Gaps. | The `GapProgress` style in `Resources/Styles/Styles.xaml`, applied to each card's bar in `SeriesGapsPage`. |
| `EmptyState` | Centered muted Tabler glyph (~30 px, 50% opacity) + one line. For zero results / empty wishlist / no gaps. | `Components/EmptyState` (muted `ti-books` glyph at 30 px and 50% opacity above one line) on Find's zero-results state, Author-works' empty state, the empty Wishlist (the line points at Refresh wishlist) and Gaps ("No gaps — you're complete"). |

**Icons:** the design is the Tabler outline set, not emoji, never mixed on one surface. Star rating stays as `★★★★☆` text. **Built today:** `TablerIcons` carries twelve glyphs: `Search` (tab icon, Find's field), `Star` (tab icon, `ResultPage`'s wishlist banner and its inert wishlist button) and `Books` (tab icon; also `EmptyState`'s default), `Book` (the cover placeholders of `BookRow`, which `AuthorWorksPage` and Find use, and of `ResultPage`), `ChevronRight` (`AuthorRow`, the collapsed other-editions row) and `ChevronDown` (the expanded one), `Check` (owned edition rows), `Refresh` and `WifiOff` (`SyncChip`), `Wifi` and `WifiOff` (the status sheet's connectivity badge), and `Barcode` and `X` (Find's scan button). `ResultPage` uses no emoji; its `→` on the "Open in app →" and "Add in app →" buttons is the design's own copy. `WishlistPage` and `SeriesGapsPage` use no emoji. No page, component or string in the app uses an emoji; the only non-ASCII symbols are text punctuation and arrows (`·`, `—`, `…`, `→`).

---

## 4. Find — tab default

**Route:** `find`. **Page style:** `Page`. **Header:** espresso, title "Find", trailing `SyncChip`.

### 4.1 State: ready (no query)
- Unified search field (`InputBg`, 1.5 px brass border, `ti-search` leading, brass scan button `ti-barcode` trailing 40×40). Placeholder "Title, author or ISBN…". Auto-focus.
- **Recent** list — last few look-ups as `BookRow`s tagged in-library (Owned) / not (Missing). **Parked** (§10): Find opens to an empty search-ready state.
- **No "updates available" prompt** (peeking the delta costs ~the same as syncing). Sync is auto and/or manual-via-status-sheet.

**Built today:** the header, the field (`InputBg`, 1.5 px brass border, leading `ti-search`) with the placeholder above and auto-focus, and a 40×40 brass `ti-barcode` button (inside a 44 dp touch target) that opens an inline camera strip (220 dp, with a green `ScanReticle` outline) and shows `ti-x` while it is open. No Recent list.

### 4.2 State: live results
Debounced (250 ms / 2-char floor, cancellation-guarded). Results **grouped** + a **`ScopeSegment` (All · Authors · Works)** directly under the field, default **All**:
- **Authors · N** group → rows: initials avatar (leather) + name + "N books" + chevron → `find/author`.
- **Works · N** group → `BookRow`s with Owned/Missing tag → `find/result`.
- **ISBN auto-detect:** a purely numeric input (10/13 digits, optional check-digit) **skips grouping** and goes straight to `find/result`. ISBN is therefore *not* a fourth segment.
- Scope filter re-scopes results instantly (no re-query needed if both already fetched).
- **Data:** `SearchAuthors` (Authors group), `SearchBooksByTitle` (Works group), `LookupByIsbn` (numeric path).

**Built today:** debounce, floor, grouping, scope segment and data sources as above (up to 30 results per group). Author rows are `AuthorRow`s (a leather initials avatar, the name, "N books" and a chevron) and push `AuthorWorksPage`. Work rows are `BookRow`s with a cover, title and stars · status line and an Owned `Badge` (every hit is owned), and a tap pushes `ResultPage` for that book (it renders from the snapshot the row already holds, with no ISBN lookup). An input of exactly 10 or 13 characters (digits, with an `X` allowed last in a 10) is an ISBN: a valid ISBN-13, or a valid ISBN-10 not starting 978 or 979 (those are most likely the first ten digits of an ISBN-13 being typed), pushes `ResultPage` after the debounce; any other ISBN-shaped input shows "Press Enter to look up this ISBN." and pushes it on Enter. Auto-open and Enter share one guard, so a single `ResultPage` is pushed. A scanned barcode pushes it directly. Zero results show `EmptyState`.

### 4.3 State: result (`ResultPage`)
- **Found:** `ResultCard` (Found) + `WorkEditionPanel` + `PrimaryButton` "Open in app →" (deep-link `/books/{id}`).
  - Answer at **work** level: "In your library" is true if the *work* is owned in any edition, even when the scanned ISBN is a different printing. The owned-edition(s) are listed; other editions of the work appear only on the online answer card (below).
  - **Data:** `GetBookEnrichedDetail` (works + editions), `IsWishlistedIsbn` (wishlist flag, may pop in late — never block the card on it).
- **Not found:** `ResultCard` (NotFound) + line "You don't own this work in any edition." + **`Badge`/Wishlist button "Add to wishlist"** (brass — **inert**, see §10) + `PrimaryButton` "Add in app →" (deep-link to web add-book with ISBN prefilled).

**Built today:** `ResultPage` has two entry points. An ISBN (scan or typed) is looked up in the cache (`LookupByIsbn`); a cache hit answers at the edition level. A Find work row passes its `BookSnapshot` instead and renders the Found card straight away, with the first of the book's ISBNs on the ISBN line (hidden when it has none) and neither the ISBN lookup nor the online path. The Found card is a `ResultCard` with "Open in app →" under it (deep-link `/books/{id}`), a `WorkEditionPanel` of every owned edition (`GetBookEnrichedDetail`) and, for a multi-Work book, a "Works in this book" list. A cache miss shows the NotFound `ResultCard` at once, with its inert "Add to wishlist" button and an "Add in app →" button (it opens `/books/add`, without the ISBN prefilled); when the phone is online, "Checking online…" appears and Bookcase's `GET /api/online/isbn/{isbn}` answers at work level, replacing the card with `OnlineFrame`: "You have this work, not this edition" (owned editions listed from the cache, with "Open in app →"), "In your library" (the cache is behind; a Sync button opens the status sheet) or "Not in your library" (the provider's title, author, publisher and year, with "Add in app →"), each with the provider's cover or the `ti-book` placeholder. Offline, or with no online answer, the "not found" card stays with the ISBN and "Add in app →". The decision and copy live in `OnlineResultFormatter`. When that answer carries a work key, `OnlineFrame` also shows an "Other editions of this work" row: disabled with an "online only" caption at first, then (once `GET /api/online/work-editions` answers) it expands to the work's editions, owned ones (an edition ISBN of the owned book, matched only when Bookcase's answer carries an owned book id) marked and first, then newest publish date first, undated last, one row per ISBN (`WorkEditionsOrdering`). With no key or a failed fetch the row stays disabled; the fetch is cancelled when the page goes away. The cache-hit card has no such row. An "On your wishlist" banner with a `ti-star` glyph appears under the answer card when `IsWishlistedIsbn` is true (checked only when there is an ISBN); the check runs after the card is on screen and is dropped if the page has closed. The "Add to wishlist" button on the NotFound card does nothing.

---

## 5. Author → works (`AuthorWorksPage`)

The screen that answers "what does this author have, and do I own it?" — one of the four core in-shop questions.

- **Header:** back + author name.
- **Summary:** "N works · M owned".
- **`ScopeSegment` (All · Missing only)** — "Missing only" is the in-shop killer: one tap to just what you don't own by this author.
- **Rows (`BookRow`):**
  - Owned → `★★★★☆ · Read` meta + Owned tag.
  - Not owned → muted (≈80% opacity), "Not owned" + a brass `ti-star` quick action (the **same inert Add-to-wishlist** as §4.3 / §10 — wiring it lights up everywhere at once).
- **Data:** `LookupByAuthor`. Pen-name aliases roll up to the canonical author (hint text explains it).

**Built today:** the page title is the author's name. `LookupByAuthor` is called with the canonical author id, so alias credits roll up. The header reads "N works · M owned" from the first render: from the owned list while offline or before the online list arrives, from the merged rows after. When the author has pen-name aliases, a muted line under the header names them ("Includes books written as Richard Bachman."), from `ICatalogCache.GetAliasNamesAsync`. Every row is a `BookRow`. Owned rows show the stars · status line and an Owned `Badge`, and a tap opens `ResultPage` for the book from its snapshot. The owned works render first from the cache. When the phone is online, Bookcase's `GET /api/online/author-works` is then asked for the author's Open Library bibliography; the works the library does not own are added after the owned ones at ≈80% opacity with "Not owned" and the first-publish year, no badge and the `ti-book` cover placeholder, and the `ScopeSegment` (All · Missing only) appears. The rows are built once and owned rows are reused when the online list arrives, so covers load once. A work Bookcase reports as owned that the phone's cache does not hold yet lists as owned with "sync to see it here", and a tap opens the book's web page. Offline, on failure, or while the call is in flight, the owned list stands alone with no segment. No owned books, or a failed cache read, shows an `EmptyState` (the failure with a friendly line, never the exception text). The merge (by owned Book id first, then normalised title, so a stale cache does not double-list) and the filter live in `AuthorWorksMerger`. The brass `ti-star` quick action on not-owned rows is not built.

---

## 6. Wishlist — tab

**Route:** `wishlist`. Framed for **proactive recall** (scenario 2: "what am I after today" / shop-owner conversations), not just reactive flagging.

- **Header:** "Wishlist" + `SyncChip`.
- **Controls:** count + a sort control (`ti-arrows-sort`). Default sort **Priority** with light group headers (High / Medium / Low); **Author** and **Series order** are the alternate sorts.
- **Rows (`BookRow`):** cover 36×52 + title 14 bold + author 12 + `Badge`s (priority pill + optional series `#N`) + **Bought** button (brass, 40 dp).
- **Bought** sets the **local** flag — hides the row and survives a wishlist refresh; an item that is gone from the server snapshot no longer shows. Animate the collapse (§9).
- **Empty:** `EmptyState`.
- **Data:** wishlist snapshot read + local bought flag. Refresh pulls `/api/wishlist-snapshot`.

**Built today:** an espresso header titled "Wishlist" with a `SyncChip` that opens the status sheet (the Shell nav bar is hidden); a leather `PrimaryButton` "Refresh wishlist" (44 dp) that pulls `/api/wishlist-snapshot` into the cache; a count line; a three-button sort segment (Priority / Author / Series, default Priority with High / Medium / Low headers). Rows are `BookRow`s: cover 56×84, title 15 bold, author 13, priority and series `Badge`s, and a brass "Bought" button (40 dp, corner radius 8). Bought fades the row out and animates its height to 0, sets the local bought flag, then reloads. A refresh keeps the bought flag of every item still in the snapshot and deletes the flag of every item the server no longer lists, in the same transaction as the rewrite. The page reads the cache when it appears and reloads it after a catalog sync finishes (which also refreshes the wishlist); the button refreshes the wishlist alone. Empty: an `EmptyState` with the `ti-books` glyph.

---

## 7. Gaps — tab (quiet)

**Route:** `gaps`. Read-only.

- **Header:** "Gaps" + `SyncChip`. Summary "N series with gaps".
- **One card per series:** name (16 bold) + progress "X of Y owned" + **`ProgressBar`** + missing volumes:
  - Numbered as leather `vol` pills: `#3`, `#7`.
  - Runs of three or more collapse: `#5–#8`.
  - **Interquels render with their display label in muted ink**, never a numbered pill: `Dawnshard (#4.5)` — must not appear to claim a numbered slot.
- **Empty:** `EmptyState` ("No gaps — you're complete").
- **Data:** `GetSeriesGaps`.

**Built today:** an espresso header titled "Gaps" with a `SyncChip` that opens the status sheet (the Shell nav bar is hidden); the summary line; one `Card` per series with name, "X of Y owned", a progress bar in the `GapProgress` style and a "Missing" header over leather `Badge.Leather` pills. A run of three or more missing slots collapses to one `#N–#M` pill (`SeriesGapFormatter.MissingParts`). Missing slots are whole numbers, so interquels never appear. The page depends only on `ICatalogCache`, the components and the status sheet. Empty: an `EmptyState` reading "No gaps — you're complete".

---

## 8. Status sheet (modal, behind the SyncChip)

The home for sync detail; **not a tab**. Presented modally.

- **Connectivity row:** Online (Online pair, `ti-wifi`) / Offline (MissTag pair, `ti-wifi-off`) + sub-label.
- **Stats card:** Last synced (age) · Books cached · Authors · Editions · Wishlist count. **No pre-counted "pending updates"** — the count is reported *after* a refresh as a result ("synced · 12 new items"), not polled ahead of time.
- **`PrimaryButton` "Refresh now"** (56 dp) — fires the `?since` watermark delta-sync of the catalog, then refreshes the wishlist (a wishlist failure leaves the catalog result standing).
- **`OutlinedButton` "Reset local cache"** — confirms ("Reset local cache?"), then `WipeAsync` clears the catalog, wishlist, meta and cover files; stays signed in; the next refresh is a full load. Disabled while a sync runs.
- **Footer:** build/version (11 px).
- **Data:** `GetMeta` (counts + last-synced), `Connectivity` (state).

**Built today:** `StatusSheetPage` has a "Sync & account" title with a Close button; a connectivity row holding a `Badge`, "Online" (Online pair, `ti-wifi`) or "Offline" (MissTag pair, `ti-wifi-off`), with a muted line under the offline badge reading "Showing your cached library. Refresh needs a connection."; a "Cached catalog" card showing "{books} books · {authors} authors · {editions} editions · {wishlist} on wishlist" (the wishlist figure counts items not marked Bought on this phone, the number the Wishlist tab lists) and "Last synced {age}"; "Refresh now" (enabled when signed in and online), which runs `SyncService.SyncCatalogAsync` (catalog, then wishlist) and shows its result line (full, or delta with updated and removed counts); a Sign in / Sign out button; "Reset local cache" behind a confirm (disabled while a sync runs); and the build footer. The sheet subscribes to `SyncService.StateChanged` while it is on screen and re-renders on each change.

### 8.1 Sync behaviour
- **On start:** `Connectivity.Current.NetworkAccess == Internet` → fire the delta sync silently in the background. No prompt.
- **While open:** subscribe to `ConnectivityChanged` → flip `SyncChip` between "synced Xh ago" and "offline".

**Built today:** `AppShell.OnAppearing` runs once per launch: it opens the cache, refreshes sign-in state and meta, and when the user is signed in and online calls `SyncCatalogAsync` (catalog, then wishlist), swallowing any failure. `SyncService` subscribes to `Connectivity.ConnectivityChanged`, updates `IsOnline` and raises `StateChanged`, which the Find chip and the open status sheet listen to.

---

## 9. Motion layer

**Principle: motion decorates the result, never gates it.** Animate containers *as* data binds, so a fast tap still feels instant. Durations 150–220 ms, decelerating, skippable. No third-party lib — `ViewExtensions` + the `Animation` class cover everything.

**Built today:** `Theming/Motion.cs` provides `InAsync` (fade + rise), `CrossFadeAsync` (dissolve one view in over another), `CollapseAsync` (fade, then height to 0) and `PulseAsync` (scale pulse); each goes straight to its final state when `Motion.Enabled` is false:

```csharp
public static class Motion
{
    public static bool Enabled = true; // set by the reduced-motion guard

    public static Task InAsync(this VisualElement v, uint ms = 190, double rise = 12)
    {
        if (!Enabled) { v.Opacity = 1; v.TranslationY = 0; return Task.CompletedTask; }
        v.Opacity = 0; v.TranslationY = rise;
        return Task.WhenAll(
            v.FadeToAsync(1, ms, Easing.CubicOut),
            v.TranslateToAsync(0, 0, ms, Easing.CubicOut));
    }
}
```

| Moment | Design treatment | Built today |
|---|---|---|
| **Result reveal** | `await resultCard.InAsync();` right after binding — answer + motion land together. | `ResultPage` calls `InAsync` on the Found or Not-found card. |
| **Cover cross-fade** | `cover.Opacity = 0; cover.Source = src; await cover.FadeTo(1, 250, Easing.CubicInOut);` — dissolves over the placeholder. | `Covers` loads through `CrossFadeAsync`: the image fades in over 180 ms (`CubicOut`) while the placeholder glyph fades out and is then hidden. Under reduced motion the image appears at once. |
| **Barcode recognised** | `HapticFeedback.Default.Perform(HapticFeedbackType.Click);` then reticle pulse `ScaleTo(1.06,90,CubicOut)`→`ScaleTo(1.0,110,CubicIn)`. Fire *before* the result renders. | As designed, in `FindPage.OnBarcodesDetected` (`PulseAsync`). |
| **Tab cross-fade** | `await ContentRoot.InAsync(rise: 6)` in each tab's `OnAppearing` — softens Shell's instant tab switch. | As designed on all three tabs; `AuthorWorksPage` also fades in on push. |
| **Incremental search** | per row `row.InAsync(rise: 8)` with `Task.Delay(i * 25)` stagger as debounced results stream in. | Each of the first ten rows (headers included) fades in with `InAsync(rise: 8)`, 30 ms after the one before; later rows are there with the list. A new search, a scope change, a cleared query or leaving the tab cancels the pass, and the rows it had not reached snap to their final state, so a stale search never keeps animating. Under reduced motion there is no delay and every row is at its final state at once. |
| **Refresh spin** | `new Animation(v => icon.Rotation = v, 0, 360).Commit(icon, "spin", length: 800, repeat: () => IsSyncing);` | `SyncChip` spins its refresh icon (800 ms a turn) while the phone is online and `SyncService.IsSyncing`, on Find, Wishlist and Gaps, which re-read the flag on every `StateChanged`; the spin stops at once under reduced motion. The status sheet shows an `ActivityIndicator` while busy. |
| **Bought toggle** | collapse (`FadeTo(0)` + height→0) instead of yanking the row. | The row fades out (160 ms) and its height animates to 0 (`CollapseAsync`) before the list reloads. |

**Reduced-motion guard** (Android system animator scale; 0 ⇒ off), built in `Platforms/Android/MainActivity.OnCreate`:

```csharp
var scale = Settings.Global.GetFloat(ContentResolver, Settings.Global.AnimatorDurationScale, 1f);
Theming.Motion.Enabled = scale > 0f;
```

**Caveat:** Shell page-level push/pop transitions are not very customisable in MAUI — element-level entrances above are the deliberate, pragmatic route.

---

## 10. Open / parked items & decisions

| Item | State | Notes |
|---|---|---|
| **Add to wishlist (local write)** | **Parked — not built** | Designed for Not-found (§4.3) and Author-works missing rows (§5); no button exists today. Wire as a local write like the Bought flag (survives refresh, reconciles on sync), in all locations at once. |
| **Gaps tab longevity** | **Watch** | Candidate for later deprecation as missing→wishlist grows. Keep self-contained. |
| **Recent-lookups list** (§4.1) | **Parked** | Find opens to an empty search-ready state. Adding it needs a lookup-history store (in-memory resets on restart; persisted = new SQLite table). |
| **Online layer (work-level ownership · author Missing · other editions)** | **Built** | The cache holds only the owned library, so all "what am I *missing*" features need online catalogue data. On a cache miss while online, the Result page asks Bookcase's `GET /api/online/isbn/{isbn}` and answers at work level (§4.3); while online, the Author-works page asks `GET /api/online/author-works` and adds the works the library does not own, with the All · Missing only segment (§5); and the Result page's online answer asks `GET /api/online/work-editions` for the other-editions row (§4.3). |

---

## 11. References

- Ground truth: `BookTracker.Web/Theme/BookTrackerTheme.cs`, `BookTracker.Mobile/**`.
- Shell tabs: <https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/shell/tabs>
- Shell navigation/routes: <https://learn.microsoft.com/en-us/dotnet/maui/fundamentals/shell/navigation>
- Theming / `AppThemeBinding`: <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/system-theme-changes>
- Basic animations: <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/animation/basic>
- Easing: <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/animation/easing>
- Custom (`Animation` class): <https://learn.microsoft.com/en-us/dotnet/maui/user-interface/animation/custom>
- Haptics: <https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/device/haptic-feedback>
- Connectivity: <https://learn.microsoft.com/en-us/dotnet/maui/platform-integration/communication/networking>
