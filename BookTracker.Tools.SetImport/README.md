# BookTracker.Tools.SetImport

A one-off console tool that reads a JSON file describing a large set (a partwork, a run of hardbacks where every volume has its own title, creators and contents) and saves it through the Application layer's own commands, so author find-or-create, pen names, `Book.UpdatedAt`, cover mirroring and every aggregate rule apply as they do in Bookcase. It is not part of either app: no page, no API route.

This README is the file's contract. `set-import.schema.json` beside it is the same contract as a JSON Schema, and `example-set.json` is a made-up set that validates against it.

## Running it

The connection comes from `ConnectionStrings__DefaultConnection` in the environment, as `BookTracker.Tools.SnapshotDump` does.

| Flag | Meaning |
|---|---|
| `--file <path>` | The set file. Required. |
| `--apply` | Write. Without it the tool only reads the file and the database and prints what it would do. This build refuses it with a message and a non-zero exit, and writes nothing. |

A run always does these in order, and stops at the first step that finds a problem:

1. **Validate the whole file.** Every problem is reported with its volume number and field (for example `volume 12: contributors[1].role: "Artist" is not a role`). Nothing is read from or written to the database while any problem is left.
2. **Plan against the database.** Each volume is one of:
   - **add**: the series holds no book at that volume number, and the volume is owned;
   - **fill**: the series holds a placeholder that Add a set made at that volume number (one Work that no other book shares, at least one edition, and no edition with an ISBN; Add a set titles it `<series>, Volume <n>`, but the title is not part of the match), and the volume is owned;
   - **already there**: the series holds a book at that volume number that is not a placeholder; it is left exactly as it is;
   - **gap**: the volume is not owned and the series holds nothing at that number; nothing is written;
   - **conflict**: the series holds two books at that number, or the volume's ISBN belongs to another book in the library.
3. **Print the plan**: one line per volume, then the totals, the series it will create or the change it will make to an existing one, and the cover addresses it refused.
4. **Write**, only with `--apply` and only when the plan has no conflict. A conflict writes nothing at all.

A second run of the same file plans every owned volume as **already there** and writes nothing.

## Matching

A volume is matched by **series name plus volume number**. The series is found by name, ignoring case and surrounding spaces; the volume number is the book's series order. Titles are never used to match, so correcting a title in the file does not add a second copy of the book; it also does not retitle a book that is already there.

## The file

UTF-8 JSON, one object with two members: `series` and `volumes`. Property names are case-sensitive and written as below; an unknown property is an error, so a misspelt field is caught rather than ignored.

### `series`

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string, 1 to 300 characters | yes | The series. Found by name if it exists, created if it does not. |
| `type` | `"Series"` or `"Collection"` | no, default `"Series"` | `Series` is a numbered run with a known length. Use it for a numbered set: only a `Series` keeps an expected count, and the expected count is what makes unowned volumes show as gaps. |
| `expectedCount` | integer, 1 or more | yes when `type` is `Series` | How many volumes the set has. When the series exists with a smaller expected count, the tool raises it to this one (and says so in the plan); it never lowers one. |
| `author` | string, up to 200 characters | no | The series' display-only author line (for example the publisher's imprint or "Various"). Used only when the series is created. |
| `publisher` | string, up to 200 characters | no | The publisher of every owned volume's edition, found or created by name. |
| `format` | a `BookFormat` name | no, default `"Hardcover"` | `Hardcover`, `TradePaperback`, `MassMarketPaperback` or `LargePrint`. |
| `category` | `"Fiction"` or `"NonFiction"` | no, default `"Fiction"` | Every volume's book category. |
| `condition` | a `BookCondition` name | no, default `"Good"` | The copy's condition for every owned volume that does not give its own: `AsNew`, `Fine`, `VeryGood`, `Good`, `Fair` or `Poor`. |

### `volumes[]`

At least one. Volume numbers are unique within the file and no higher than `expectedCount` when the series type is `Series`. The order of the array does not matter.

| Field | Type | Required | Meaning |
|---|---|---|---|
| `volume` | integer, 1 or more | yes | The volume (spine) number: the book's series order. |
| `title` | string, 1 to 300 characters | yes | The book's title. |
| `subtitle` | string, up to 300 characters | no | The book's Work's subtitle when `works` is not given. |
| `owned` | boolean | yes | Whether Drew owns this volume. See below. |
| `condition` | a `BookCondition` name | no | The copy's condition, overriding the series' `condition`. |
| `isbn` | string | no | ISBN-10 or ISBN-13; hyphens and spaces are removed before it is checked and saved. Must not belong to another book in the library. |
| `published` | `"YYYY"`, `"YYYY-MM"` or `"YYYY-MM-DD"` | no | The edition's publication date, saved with the precision given. |
| `coverUrl` | string, an `https` address | no | The cover. See Covers. |
| `contributors` | array of contributors | yes, at least one, unless every entry in `works` has its own | Who made the book. Credited on the book's one Work when `works` is not given, and inherited by any entry in `works` that has no contributors of its own. |
| `works` | array of works | no | The Works the book collects. When it is left out, the book gets **one Work titled like the book** (with `subtitle`), credited to `contributors`. |
| `notes` | array of strings | no | Lines for the **book's** notes, joined one per line in the order given: the collected stories, for example `"Strip name: Story title (Progs 1-10)"`. Book notes have no length limit, so no list is cut short. |

### Contributors

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string, 1 to 200 characters | yes | The person, found or created by name the way the app's Add book page does it, pen names included. |
| `role` | an `AuthorRole` name | no, default `"Author"` | `Author`, `Editor`, `Translator`, `Illustrator`, `Adaptor`, `Compiler`, `Foreword` or `Contributor`. |

For comics, a **writer is `Author` and an artist is `Illustrator`**. Colourists and letterers, where a set credits them, are `Contributor`. There is no separate artist role; adding one is a change to the data model and a decision of its own, not something this tool does.

### `works[]`

| Field | Type | Required | Meaning |
|---|---|---|---|
| `title` | string, 1 to 300 characters | yes | The Work's title. |
| `subtitle` | string, up to 300 characters | no | The Work's subtitle. |
| `contributors` | array of contributors | no | Who made this Work. Left out or empty, it inherits the volume's `contributors`. |
| `firstPublished` | integer year | no | When the Work first appeared, saved with year precision. |

The Works are attached in the order given.

## Owned and unowned volumes

- An **owned** volume becomes a Book in the series at its volume number, with its Works, one Edition (the series' publisher and format, the volume's ISBN, date and cover) and one Copy in the volume's condition.
- An **unowned** volume writes nothing. With a `Series` type and its expected count, the number shows as a gap in the series on both apps, as any missing volume does. Its details stay in the file, so when Drew buys it, setting `owned` to `true` and running the file again adds just that volume.
- A volume that is unowned in the file but already in the library is left alone and reported as **already there**: the tool never removes a book.

## Filling a placeholder

When Add a set already made a placeholder at the volume's number, the tool fills it instead of adding a second book: the book's title, cover and notes; its one Work takes the title, subtitle and contributors of the volume's first Work (the book itself when `works` is left out), and any further `works` are added after it; its edition's ISBN, date, publisher, format and cover. The copy, its condition, the book's status, rating and tags stay as they were.

## Covers

`coverUrl` must be an `https` address; anything else fails validation. The image itself is fetched under the same rules as the site's cover mirror (a public host, at most three redirects, JPEG, PNG, GIF or WebP, at most 10 MiB). An address those rules refuse is left off the book, which is saved without a cover, and the address is listed in the run's report so it can be fixed in the file and filled in by hand.

## Example

`example-set.json` is a three-volume made-up set: one owned volume credited at book level with its stories in `notes`, one owned volume with two `works` of its own, and one unowned volume that becomes a gap.
