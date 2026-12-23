<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import AddMultipleWorksDialog from './AddMultipleWorksDialog.vue';
import AddWorkDialog from './AddWorkDialog.vue';
import BookEditDialog from './BookEditDialog.vue';
import CollectionStateControl from './CollectionStateControl.vue';
import ContentsDialog from './ContentsDialog.vue';
import CopyEditDialog from './CopyEditDialog.vue';
import DialogTitle from './DialogTitle.vue';
import EditionCoverDialog from './EditionCoverDialog.vue';
import EditionImagesStrip from './EditionImagesStrip.vue';
import EditionEditDialog from './EditionEditDialog.vue';
import BookCover from './BookCover.vue';
import LendDialog, { type LendableCopy } from './LendDialog.vue';
import { problemText } from '../api/problemText';
import {
  mdiArchive,
  mdiCamera,
  mdiChevronDown,
  mdiChevronUp,
  mdiDeleteOutline,
  mdiFormatListNumbered,
  mdiKeyboardReturn,
  mdiLinkOff,
  mdiPencil,
  mdiPlus,
  mdiRestore,
  mdiSwapVertical,
  mdiTrayArrowUp,
} from '../theme/icons';
import RemoveCopyDialog from './RemoveCopyDialog.vue';
import RowAction from './RowAction.vue';
import StatusChip from './StatusChip.vue';
import { bookStatusColors } from './bookStatusColors';
import ReorderWorksDialog from './ReorderWorksDialog.vue';
import SuggestField from './SuggestField.vue';
import WorkEditDialog from './WorkEditDialog.vue';
import { formatDay, isOverdue, ordinalEdition, removalLabel, splitWords } from './bookDetailFormat';

type BookDetail = components['schemas']['BookDetail'];
type SynopsisDetail = components['schemas']['SynopsisDetail'];
type CopyDetail = components['schemas']['CopyDetail'];
type CopyDisposition = components['schemas']['CopyDisposition'];
type EditionDetail = components['schemas']['EditionDetail'];
type WorkDetail = components['schemas']['WorkDetail'];

// `id` is the route's :id; `client` lets tests stand in for the server.
const props = defineProps<{ id: string; client?: ApiClient }>();

type LoadState = { status: 'loading' } | { status: 'ready'; book: BookDetail } | { status: 'not-found' } | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
// Today on the phone's own calendar, as yyyy-mm-dd, for the overdue check.
const now = new Date();
const today = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;

// The server always sends a disposition; a copy without one is owned.
function isOwned(copy: CopyDetail): boolean {
  return (copy.disposition ?? 'Owned') === 'Owned';
}

// Copies are numbered among the owned ones only, so a removed copy leaves no gap.
function ownedNumber(copies: CopyDetail[], copy: CopyDetail): number {
  return copies.filter(isOwned).indexOf(copy) + 1;
}

// The copies an image can be tied to: the owned ones, under the numbers the page
// shows, then the removed ones, which have no number but stay named so an image
// still tied to one does not show a raw id.
function imageCopies(copies: CopyDetail[]): { value: number; title: string }[] {
  const owned = copies.filter(isOwned).map((copy) => ({
    value: Number(copy.id),
    title: `Copy ${ownedNumber(copies, copy)}${copy.label ? ` (${copy.label})` : ''}`,
  }));
  const removed = copies.filter((copy) => !isOwned(copy)).map((copy) => ({
    value: Number(copy.id),
    title: `Copy (removed${copy.label ? `, ${copy.label}` : ''})`,
  }));
  return [...owned, ...removed];
}

function singleSubtitle(book: BookDetail): string | null | undefined {
  return book.works.length === 1 ? book.works[0]?.subtitle : null;
}

// The first work's author, with a count of the others on a compendium.
function authorLine(book: BookDetail): string {
  const name = book.works[0]?.authorName;
  if (!name) return '';
  return book.works.length > 1 ? `${name} (+ ${book.works.length - 1} more)` : name;
}

// A compendium lists its works as collapsed rows, with a filter once the list is long.
const FILTER_FROM = 11;
const workFilter = ref<string | null>('');
const expandedWorks = ref<Set<number>>(new Set());

function toggleWork(id: number) {
  const next = new Set(expandedWorks.value);
  if (!next.delete(id)) next.add(id);
  expandedWorks.value = next;
}

// An edition's copies fold under an "N copies" toggle, as in Blazor. They start
// folded: the page's own Lend and Returned buttons cover a visit to lend a copy,
// and the toggle says when one of the edition's copies is lent out.
const expandedEditions = ref<Set<number>>(new Set());

function toggleEdition(id: number) {
  const next = new Set(expandedEditions.value);
  if (!next.delete(id)) next.add(id);
  expandedEditions.value = next;
}

function plural(count: number, one: string, many: string): string {
  return `${count} ${count === 1 ? one : many}`;
}

function copiesToggleLabel(edition: EditionDetail): string {
  const owned = edition.copies.filter(isOwned);
  const lent = owned.filter((c) => c.openLoan).length;
  const removed = edition.copies.length - owned.length;
  return [
    plural(owned.length, 'copy', 'copies'),
    lent ? `${lent} lent` : '',
    removed ? `${removed} removed` : '',
  ].filter(Boolean).join(' · ');
}

// The Editions card header: "1 edition · 2 copies", with removed copies counted apart.
function editionsSummary(book: BookDetail): string {
  const copies = book.editions.flatMap((e) => e.copies);
  const owned = copies.filter(isOwned).length;
  const removed = copies.length - owned;
  return [
    plural(book.editions.length, 'edition', 'editions'),
    plural(owned, 'copy', 'copies'),
    removed ? `${removed} removed` : '',
  ].filter(Boolean).join(' · ');
}

// The filter applies only while its box shows, so removing works below the threshold
// cannot leave the list filtered by text the user can no longer see.
function filteredWorks(works: WorkDetail[], filter: string | null): WorkDetail[] {
  const needle = works.length >= FILTER_FROM ? (filter ?? '').trim().toLowerCase() : '';
  if (!needle) return works;
  return works.filter((w) => w.title.toLowerCase().includes(needle) || w.authorName.toLowerCase().includes(needle));
}

function seriesLabel(book: BookDetail): string {
  const series = book.series;
  if (!series) return '';
  const kind = series.type === 'Collection' ? 'Collection' : 'Series';
  return series.orderLabel ? `${kind}: ${series.name} (#${series.orderLabel})` : `${kind}: ${series.name}`;
}

function synopsisSource(synopsis: SynopsisDetail): string {
  return synopsis.source === 'None' || synopsis.source === 'Manual' ? '' : `Source: ${splitWords(synopsis.source)}`;
}

type TagDetail = components['schemas']['TagDetail'];
type BookStatus = components['schemas']['BookStatus'];

const statuses: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];

// The editable fields, copied from the loaded book so a failed save can put the
// last saved value back.
const rating = ref(0);
const status = ref<BookStatus>('Unread');
const notes = ref('');
const savedNotes = ref('');
const notesSaving = ref(false);
const tags = ref<TagDetail[]>([]);
const tagInput = ref('');
const editError = ref('');
const notice = ref('');

const notesDirty = computed(() => notes.value !== savedNotes.value);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

function sortTags(list: TagDetail[]): TagDetail[] {
  return [...list].sort((a, b) => a.name.localeCompare(b.name));
}

function bookId(): number {
  return Number(props.id);
}

// What a 404 means for each save; the server's "Book 5 not found." is not for people.
const bookGone = 'That book no longer exists.';
const copyGone = 'That copy no longer exists; the page has been reloaded.';
const workGone = 'That work is no longer on this book; the page has been reloaded.';

// Runs one save; a refusal or a network failure shows a message and answers false.
// A 404 shows the caller's own words (notFound, required); any other refusal shows
// the server's own reason when it gave one.
async function save(
  what: string,
  run: () => Promise<{ response: Response; error?: unknown }>,
  notFound: string,
): Promise<boolean> {
  editError.value = '';
  try {
    const { response, error } = await run();
    if (response.ok) return true;
    editError.value = (response.status === 404 && notFound)
      || problemText(error)
      || `Could not save the ${what}. The server answered ${response.status}.`;
  } catch {
    editError.value = `Could not save the ${what}. Check your connection and try again.`;
  }
  return false;
}

// Counts rating changes, so a failed save only puts its old value back when no
// newer change has been made since.
let ratingSeq = 0;

async function setRating(value: string | number) {
  const previous = rating.value;
  const seq = ++ratingSeq;
  rating.value = Number(value);
  const sent = rating.value;
  const ok = await save('rating', () =>
    api().PUT('/api/books/{bookId}/rating', { params: { path: { bookId: bookId() } }, body: { rating: sent } }), bookGone);
  if (!ok && seq === ratingSeq) rating.value = previous;
}

async function setStatus(value: BookStatus) {
  const previous = status.value;
  status.value = value;
  const ok = await save('status', () =>
    api().PUT('/api/books/{bookId}/status', { params: { path: { bookId: bookId() } }, body: { status: value } }), bookGone);
  if (!ok) status.value = previous;
}

// Notes save themselves, as the Blazor page's do: 800 ms after the last
// keystroke, and at once when the box loses focus.
const notesDebounceMs = 800;
let notesTimer: ReturnType<typeof setTimeout> | undefined;

function onNotesInput(text: string | null) {
  notes.value = text ?? '';
  clearTimeout(notesTimer);
  notesTimer = setTimeout(() => void saveNotes(), notesDebounceMs);
}

let notesInflight: Promise<boolean> | null = null;
// Counts finished notes saves, so a reload that started before one does not
// bring back the older notes it read.
let notesSavesDone = 0;

// Answers whether the notes are saved when it returns.
async function saveNotes(): Promise<boolean> {
  clearTimeout(notesTimer);
  while (notesInflight) await notesInflight;
  if (!notesDirty.value) return true;
  notesSaving.value = true;
  const sent = notes.value;
  notesInflight = save('notes', () =>
    api().PUT('/api/books/{bookId}/notes', { params: { path: { bookId: bookId() } }, body: { notes: sent } }), bookGone);
  const ok = await notesInflight;
  notesInflight = null;
  notesSaving.value = false;
  if (ok) {
    savedNotes.value = sent;
    notesSavesDone++;
  }
  // Text typed while the save was in flight gets its own save.
  if (ok && notesDirty.value) notesTimer = setTimeout(() => void saveNotes(), notesDebounceMs);
  return ok;
}

// A refused save keeps the user on the page, with the error showing, rather than
// losing what they typed. After a delete there is nothing left to save to.
let leaving = false;
onBeforeRouteLeave(async () => {
  if (leaving || state.value.status !== 'ready') return true;
  return await saveNotes();
});

const notesState = computed(() => (notesSaving.value ? 'saving…' : notesDirty.value ? 'unsaved' : 'saved'));

async function addTag(name: string | null | undefined) {
  const trimmed = (name ?? '').trim();
  tagInput.value = '';
  if (!trimmed) return;
  // A casing variant of a chip already there is not added again.
  if (tags.value.some((t) => t.name.toLowerCase() === trimmed.toLowerCase())) return;
  editError.value = '';
  try {
    const { data, response } = await api().POST('/api/books/{bookId}/tags', {
      params: { path: { bookId: bookId() } },
      body: { name: trimmed },
    });
    if (!data) {
      editError.value = `Could not add the tag. The server answered ${response.status}.`;
      return;
    }
    // The stored name may differ in casing from what was typed.
    if (!tags.value.some((t) => t.id === data.id)) tags.value = sortTags([...tags.value, data]);
  } catch {
    editError.value = 'Could not add the tag. Check your connection and try again.';
  }
}

async function removeTag(tag: TagDetail) {
  const ok = await save('tag', () =>
    api().DELETE('/api/books/{bookId}/tags/{tagId}', { params: { path: { bookId: bookId(), tagId: Number(tag.id) } } }), bookGone);
  if (ok) tags.value = tags.value.filter((t) => t.id !== tag.id);
}

// Existing tags the book does not have yet.
async function suggestTags(q: string): Promise<string[]> {
  const { data } = await api().GET('/api/tags/suggestions', { params: { query: { q } } });
  const have = new Set(tags.value.map((t) => t.name.toLowerCase()));
  return (data ?? []).filter((n) => !have.has(n.toLowerCase()));
}

// Leaving through the router saves the notes first (above); this covers the
// page being unmounted any other way.
onBeforeUnmount(() => {
  clearTimeout(notesTimer);
  if (!leaving && state.value.status === 'ready' && notesDirty.value) void saveNotes();
});

const router = useRouter();
const editOpen = ref(false);
const workEditId = ref<number | null>(null);
const workEditOpen = ref(false);
const editionEditId = ref<number | null>(null);
const editionEditOpen = ref(false);
const editionAddOpen = ref(false);
// The copy dialog adds to copyEditionId, or edits copyEditId when it is set.
const copyEditionId = ref<number | null>(null);
const copyEditId = ref<number | undefined>(undefined);
const copyOpen = ref(false);
const coverEditionId = ref<number | null>(null);
const coverOpen = ref(false);

// An edition saved without its cover photo shows why where other save problems show.
function onEditionSaved(warning?: string) {
  editError.value = warning ?? '';
  void load(true);
}

function openCopyDialog(editionId: number, copyId?: number) {
  copyEditionId.value = editionId;
  copyEditId.value = copyId;
  copyOpen.value = true;
}

// The remove dialog works on one copy at a time; a copy lost or damaged is then
// offered for the wishlist.
const removeCopyId = ref<number | null>(null);
const removeCopyLabel = ref('');
const removeOpen = ref(false);
const wishlistCopyId = ref<number | null>(null);
const wishlistOpen = ref(false);
const wishlistAdding = ref(false);

function openRemoveDialog(copyId: number, label: string) {
  removeCopyId.value = copyId;
  removeCopyLabel.value = label;
  removeOpen.value = true;
}

function onRemoved(copyId: number, reason: CopyDisposition) {
  editError.value = '';
  notice.value = 'Copy removed';
  if (reason === 'Lost' || reason === 'Damaged') {
    wishlistCopyId.value = copyId;
    wishlistOpen.value = true;
  }
  void load(true);
}

async function restoreCopy(copyId: number) {
  notice.value = '';
  const restored = await save('copy', () =>
    api().DELETE('/api/copies/{copyId}/removal', { params: { path: { copyId } } }), copyGone);
  if (restored) notice.value = 'Copy restored';
  void load(true);
}

// Lending: the dialog lends the copies of this book that are free, seeded with
// the copy whose Lend was pressed. A free copy is owned and not on loan.
const lendOpen = ref(false);
const lendSeedId = ref<number | null>(null);
const returning = ref(false);

function ownedCopies(book: BookDetail): { edition: EditionDetail; copy: CopyDetail }[] {
  return book.editions.flatMap((edition) => edition.copies.filter(isOwned).map((copy) => ({ edition, copy })));
}

// This book's free owned copies: the Lend dialog's "Add another copy" choices
// (its search adds copies of any other book).
function lendableCopies(book: BookDetail): LendableCopy[] {
  return ownedCopies(book)
    .filter(({ copy }) => !copy.openLoan)
    .map(({ edition, copy }) => ({
      copyId: Number(copy.id),
      label: `${edition.formatDisplay} · Copy ${ownedNumber(edition.copies, copy)}${copy.label ? ` (${copy.label})` : ''}`,
    }));
}

function firstFreeCopyId(book: BookDetail): number | null {
  const first = ownedCopies(book).find(({ copy }) => !copy.openLoan);
  return first ? Number(first.copy.id) : null;
}

// "Lent to Ann, Bob" when every owned copy is out; null otherwise.
function lentToLabel(book: BookDetail): string | null {
  const owned = ownedCopies(book);
  if (owned.length === 0 || firstFreeCopyId(book) !== null) return null;
  return `Lent to ${[...new Set(owned.map(({ copy }) => copy.openLoan!.borrowerName))].join(', ')}`;
}

function openLoanIds(book: BookDetail): number[] {
  return ownedCopies(book).flatMap(({ copy }) => (copy.openLoan ? [Number(copy.openLoan.loanId)] : []));
}

function openLendDialog(copyId: number) {
  lendSeedId.value = copyId;
  lendOpen.value = true;
}

function onLent(message: string) {
  editError.value = '';
  notice.value = message;
  void load(true);
}

const loanGone = 'That loan no longer exists; the page has been reloaded.';

async function returnLoan(loanId: number) {
  if (returning.value) return;
  notice.value = '';
  returning.value = true;
  try {
    const returned = await save('return', () =>
      api().POST('/api/loans/{loanId}/return', { params: { path: { loanId } } }), loanGone);
    if (returned) notice.value = 'Marked returned';
  } finally {
    returning.value = false;
  }
  void load(true);
}

// One return at a time, as the Blazor page does; the first refusal stops the
// run and shows, and the page reloads once either way.
async function returnAllLoans(loanIds: number[]) {
  notice.value = '';
  returning.value = true;
  let returned = 0;
  try {
    for (const loanId of loanIds) {
      if (!await save('return', () => api().POST('/api/loans/{loanId}/return', { params: { path: { loanId } } }), loanGone)) break;
      returned++;
    }
  } finally {
    returning.value = false;
  }
  if (returned === loanIds.length) notice.value = returned === 1 ? 'Marked returned' : `${returned} copies marked returned`;
  void load(true);
}

async function addToWishlist() {
  const copyId = wishlistCopyId.value;
  if (copyId === null) return;
  wishlistAdding.value = true;
  notice.value = '';
  editError.value = '';
  try {
    const { data, response } = await api().POST('/api/books/{bookId}/copies/{copyId}/wishlist', {
      params: { path: { bookId: bookId(), copyId } },
    });
    if (data) notice.value = data.outcome === 'Added' ? 'Added to your wishlist' : 'Already on your wishlist';
    else editError.value = `Could not add to the wishlist. The server answered ${response.status}.`;
  } catch {
    editError.value = 'Could not add to the wishlist. Check your connection and try again.';
  } finally {
    wishlistAdding.value = false;
    wishlistOpen.value = false;
  }
}

const reorderOpen = ref(false);
const addWorkOpen = ref(false);
const addMultipleOpen = ref(false);

// After works are added to a book not yet called a verified collection, offer
// to mark it verified; it is never marked without a press.
const verifyOffer = ref(false);
const verifying = ref(false);

function offerVerify() {
  const current = state.value.status === 'ready' ? (state.value.book.collectionState ?? 'NothingSaid') : 'Verified';
  verifyOffer.value = current === 'NothingSaid' || current === 'Suspected' || current === 'NotVerified';
}

function onWorkSaved() {
  void load(true);
  offerVerify();
}

async function markVerified() {
  verifying.value = true;
  editError.value = '';
  try {
    const { response } = await (props.client ?? getApiClient()).PUT('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: bookId() } },
      body: { state: 'Verified' },
    });
    if (response.ok) {
      verifyOffer.value = false;
      void load(true);
    } else {
      editError.value = `Could not mark the book verified. The server answered ${response.status}.`;
    }
  } catch {
    editError.value = 'Could not mark the book verified. Check your connection and try again.';
  } finally {
    verifying.value = false;
  }
}

function onCollectionStateChanged() {
  verifyOffer.value = false;
  void load(true);
}

function onWorksAdded(added: number) {
  void load(true);
  offerVerify();
  notice.value = `Added ${added} ${added === 1 ? 'work' : 'works'} to the book.`;
}
const contentsOpen = ref(false);

// The first work's author, unless that credit names more than one person.
const suggestedContentsAuthor = computed(() => {
  const name = (state.value.status === 'ready' ? state.value.book.works[0]?.authorName : '') ?? '';
  return !name.trim() || name.includes(' & ') || name.includes(',') ? '' : name;
});

function onContentsSaved(result: { added: number; skipped: number }) {
  void load(true);
  offerVerify();
  notice.value = `Added ${result.added} ${result.added === 1 ? 'work' : 'works'} to the book`
    + `${result.skipped > 0 ? `, skipped ${result.skipped} already on it` : ''}.`;
}
const removeWorkTarget = ref<WorkDetail | null>(null);
const removingWork = ref(false);

async function removeWork() {
  const target = removeWorkTarget.value;
  if (!target) return;
  removingWork.value = true;
  const removed = await save('work', () =>
    api().DELETE('/api/books/{bookId}/works/{workId}', {
      params: { path: { bookId: bookId(), workId: Number(target.id) } },
    }), workGone);
  removingWork.value = false;
  removeWorkTarget.value = null;
  if (removed) notice.value = 'Work removed';
  void load(true);
}

const deleteOpen = ref(false);
const deleting = ref(false);
const deleteError = ref('');

async function deleteBook() {
  deleting.value = true;
  deleteError.value = '';
  try {
    const { error, response } = await api().DELETE('/api/books/{bookId}', { params: { path: { bookId: bookId() } } });
    if (response.ok) {
      leaving = true;
      clearTimeout(notesTimer);
      deleteOpen.value = false;
      await router.push({ name: 'home' });
      return;
    }
    deleteError.value = (error as { detail?: string } | undefined)?.detail
      ?? `Could not delete the book. The server answered ${response.status}.`;
  } catch {
    deleteError.value = 'Could not delete the book. Check your connection and try again.';
  } finally {
    deleting.value = false;
  }
}

// How many refreshes are in flight; the images strip waits for them to finish
// before it lets another move be worked out from the order on screen.
const refreshing = ref(0);

// A refresh after an edit keeps the page showing. Every load, the retry after a
// failed one included, keeps notes typed since the last save, and keeps notes
// saved while it was in flight: the server's older text must not replace them.
async function load(refresh = false) {
  if (!refresh) state.value = { status: 'loading' };
  const savesAtStart = notesSavesDone;
  if (refresh) refreshing.value++;
  try {
    const client = props.client ?? getApiClient();
    const { data, response } = await client.GET('/api/books/{bookId}', {
      params: { path: { bookId: Number(props.id) } },
    });
    if (data) {
      rating.value = Number(data.rating);
      status.value = data.status;
      if (!notesDirty.value && notesSavesDone === savesAtStart) {
        notes.value = data.notes ?? '';
        savedNotes.value = notes.value;
      }
      tags.value = sortTags(data.tags);
      state.value = { status: 'ready', book: data };
    }
    else if (response.status === 404) state.value = { status: 'not-found' };
    else state.value = { status: 'failed', message: `The server answered ${response.status}.` };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  } finally {
    if (refresh) refreshing.value--;
  }
}

const route = useRoute();

// The recon list's "Add works" opens the page with the add-work dialog ready.
// The flag is dropped from the address once used, so a reload does not reopen it.
onMounted(async () => {
  await load();
  if (route?.query.addWork !== '1') return;
  if (state.value.status === 'ready') addWorkOpen.value = true;
  const query = { ...route.query };
  delete query.addWork;
  void router?.replace({ query });
});
</script>

<template>
  <v-container>
    <div
      v-if="state.status === 'loading'"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>

    <template v-else-if="state.status === 'not-found'">
      <v-alert
        type="warning"
        class="mb-4"
        data-test="not-found"
      >
        No book with ID {{ id }} exists.
      </v-alert>
      <v-btn
        :to="{ name: 'library' }"
        variant="outlined"
        data-test="library-link"
      >
        Library
      </v-btn>
    </template>

    <template v-else-if="state.status === 'failed'">
      <v-alert
        type="error"
        class="mb-4"
        data-test="failed"
      >
        {{ state.message }}
      </v-alert>
      <v-btn
        color="primary"
        data-test="retry"
        @click="load()"
      >
        Try again
      </v-btn>
    </template>

    <template v-else>
      <v-card class="mb-4">
        <v-card-text class="d-flex ga-4">
          <book-cover
            :src="state.book.coverUrl"
            :alt="`Cover of ${state.book.title}`"
            :width="120"
          />
          <div class="flex-grow-1 header-text">
            <h1
              class="bc-page-title book-title"
              data-test="title"
            >
              {{ state.book.title }}
            </h1>
            <p
              v-if="singleSubtitle(state.book)"
              class="text-title-small"
            >
              {{ singleSubtitle(state.book) }}
            </p>
            <p
              v-if="authorLine(state.book)"
              class="text-body-large"
              data-test="author-line"
            >
              {{ authorLine(state.book) }}
            </p>
            <p
              v-if="state.book.series"
              class="text-body-large"
            >
              <router-link
                :to="`/series/${state.book.series.id}`"
                data-test="series"
              >
                {{ seriesLabel(state.book) }}
              </router-link>
            </p>
            <div class="d-flex flex-wrap align-center ga-2 mt-2">
              <v-chip-group
                :model-value="status"
                column
                mandatory
                role="group"
                aria-label="Status"
                data-test="status"
                @update:model-value="setStatus"
              >
                <status-chip
                  v-for="item in statuses"
                  :key="item"
                  :value="item"
                  :aria-pressed="item === status"
                  :outlined="item !== status"
                  :color="bookStatusColors[item]"
                  :class="{ 'font-weight-bold': item === status }"
                  :data-test="`status-${item}`"
                >
                  {{ item }}
                </status-chip>
              </v-chip-group>
              <v-chip variant="outlined">
                {{ state.book.category === 'Fiction' ? 'Fiction' : 'Non-Fiction' }}
              </v-chip>
              <v-rating
                :model-value="rating"
                density="compact"
                size="small"
                color="secondary"
                clearable
                data-test="rating"
                @update:model-value="setRating"
              />
            </div>
            <div class="d-flex flex-wrap align-center ga-2 mt-2">
              <v-btn
                v-if="firstFreeCopyId(state.book) !== null"
                :prepend-icon="mdiTrayArrowUp"
                size="small"
                variant="outlined"
                color="primary"
                data-test="lend"
                @click="openLendDialog(firstFreeCopyId(state.book)!)"
              >
                Lend
              </v-btn>
              <v-chip
                v-else-if="lentToLabel(state.book)"
                size="small"
                color="warning"
                variant="outlined"
                data-test="lent-to"
              >
                {{ lentToLabel(state.book) }}
              </v-chip>
              <v-btn
                v-if="openLoanIds(state.book).length"
                :prepend-icon="mdiKeyboardReturn"
                size="small"
                variant="outlined"
                color="primary"
                :disabled="returning"
                data-test="return-all"
                @click="returnAllLoans(openLoanIds(state.book))"
              >
                Return all
              </v-btn>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title>Details</v-card-title>
        <v-card-text>
          <div
            v-if="state.book.synopsis"
            class="mb-4"
            data-test="book-synopsis"
          >
            <div
              v-if="state.book.works.some((w) => w.synopsis)"
              class="text-body-small text-primary"
            >
              About this book
            </div>
            <p class="text-pre-wrap">
              {{ state.book.synopsis.text }}
            </p>
            <div class="text-body-small">
              {{ synopsisSource(state.book.synopsis) }}
            </div>
          </div>
          <v-alert
            v-if="editError"
            type="error"
            density="compact"
            class="mb-4"
            data-test="edit-error"
          >
            {{ editError }}
          </v-alert>
          <v-alert
            v-if="notice"
            type="success"
            density="compact"
            closable
            class="mb-4"
            data-test="notice"
            @click:close="notice = ''"
          >
            {{ notice }}
          </v-alert>
          <v-alert
            v-if="verifyOffer"
            type="info"
            density="compact"
            class="mb-4"
            data-test="verify-offer"
          >
            Are the works of this collection now right?
            <template #append>
              <v-btn
                size="small"
                variant="outlined"
                :disabled="verifying"
                data-test="verify-offer-accept"
                @click="markVerified"
              >
                Mark verified
              </v-btn>
            </template>
          </v-alert>
          <div
            class="mb-4"
            data-test="notes"
          >
            <div
              class="text-body-small mb-1"
              data-test="notes-state"
            >
              <span class="text-primary">Notes</span> — {{ notesState }}
            </div>
            <v-textarea
              :model-value="notes"
              placeholder="Notes about this book..."
              variant="outlined"
              rows="3"
              hide-details
              data-test="notes-input"
              @update:model-value="onNotesInput"
              @blur="saveNotes"
            />
          </div>
          <div data-test="tags">
            <div class="text-body-small text-primary">
              Tags
            </div>
            <div class="d-flex flex-wrap ga-1 mt-1">
              <v-chip
                v-for="tag in tags"
                :key="tag.id"
                size="small"
                variant="outlined"
                closable
                data-test="tag"
                @click:close="removeTag(tag)"
              >
                {{ tag.name }}
              </v-chip>
            </div>
            <div class="d-flex align-center ga-2 mt-2">
              <SuggestField
                v-model="tagInput"
                :fetch-suggestions="suggestTags"
                label="Add a tag"
                hint="Press Enter or pick a suggestion"
                persistent-hint
                density="compact"
                variant="outlined"
                data-test="tag-input"
                @commit="addTag"
              />
              <v-btn
                :prepend-icon="mdiPlus"
                size="small"
                :disabled="!tagInput.trim()"
                data-test="tag-add"
                @click="addTag(tagInput)"
              >
                Add
              </v-btn>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title class="d-flex flex-wrap align-center ga-1">
          <span>{{ state.book.works.length === 1 ? 'Work' : 'Works in this book' }}</span>
          <span
            v-if="state.book.works.length > 1"
            class="card-count text-medium-emphasis"
            data-test="work-count"
          >{{ state.book.works.length }}</span>
        </v-card-title>
        <div
          class="px-4 pb-2"
          data-test="book-collection-state"
        >
          <div class="text-body-small text-medium-emphasis mb-1">
            Collection
          </div>
          <collection-state-control
            :book-id="bookId()"
            :state="state.book.collectionState ?? 'NothingSaid'"
            :client="client"
            @changed="onCollectionStateChanged"
          />
        </div>
        <!-- Outside the title, whose text never wraps, so on a phone the buttons
             wrap onto a second line instead of running past the card's edge. -->
        <div
          class="d-flex flex-wrap ga-1 px-4"
          data-test="work-actions"
        >
          <row-action
            :icon="mdiPlus"
            data-test="add-work"
            @click="addWorkOpen = true"
          >
            Add work
          </row-action>
          <row-action
            :icon="mdiPlus"
            data-test="add-multiple-works"
            @click="addMultipleOpen = true"
          >
            Add multiple works
          </row-action>
          <row-action
            :icon="mdiFormatListNumbered"
            data-test="contents-open"
            @click="contentsOpen = true"
          >
            Contents
          </row-action>
          <row-action
            v-if="state.book.works.length > 1"
            :icon="mdiSwapVertical"
            data-test="reorder-works"
            @click="reorderOpen = true"
          >
            Reorder
          </row-action>
        </div>
        <v-card-text>
          <v-text-field
            v-if="state.book.works.length >= FILTER_FROM"
            v-model="workFilter"
            placeholder="Filter by title or author..."
            variant="outlined"
            density="compact"
            clearable
            hide-details
            class="mb-3"
            data-test="work-filter"
          />
          <p
            v-if="!filteredWorks(state.book.works, workFilter).length && state.book.works.length"
            class="text-body-medium"
            data-test="no-works-match"
          >
            No works match "{{ workFilter }}".
          </p>
          <div
            v-for="(work, index) in filteredWorks(state.book.works, workFilter)"
            :key="work.id"
            data-test="work"
          >
            <v-divider
              v-if="index > 0"
              class="my-3"
            />
            <button
              v-if="state.book.works.length > 1"
              type="button"
              class="work-row d-flex align-center ga-2 w-100 text-left"
              :aria-expanded="expandedWorks.has(Number(work.id))"
              data-test="work-toggle"
              @click="toggleWork(Number(work.id))"
            >
              <v-icon :icon="expandedWorks.has(Number(work.id)) ? mdiChevronUp : mdiChevronDown" />
              <span class="work-row-text">
                <span class="d-block text-body-large">{{ work.title }}</span>
                <span class="d-block text-body-small text-medium-emphasis">{{ work.authorName }}</span>
              </span>
            </button>
            <div
              v-else
              class="text-body-large"
            >
              {{ work.title }}
            </div>
            <div v-if="state.book.works.length === 1 || expandedWorks.has(Number(work.id))">
              <div
                v-if="work.subtitle && state.book.works.length > 1"
                class="text-body-medium"
              >
                {{ work.subtitle }}
              </div>
              <div class="text-body-medium">
                <router-link
                  v-if="work.leadAuthorId"
                  :to="`/authors/${work.leadAuthorId}`"
                  data-test="author-link"
                >
                  {{ work.authorName }}
                </router-link>
                <template v-else>
                  {{ work.authorName }}
                </template>
              </div>
              <div
                v-if="work.firstPublishedDisplay"
                class="text-body-medium"
              >
                First published: {{ work.firstPublishedDisplay }}
              </div>
              <div
                v-if="work.genres.length"
                class="d-flex flex-wrap ga-1 mt-1"
              >
                <v-chip
                  v-for="genre in work.genres"
                  :key="genre"
                  size="small"
                  variant="outlined"
                >
                  {{ genre }}
                </v-chip>
              </div>
              <div class="d-flex flex-wrap ga-1 mt-1">
                <row-action
                  :icon="mdiPencil"
                  data-test="edit-work"
                  @click="workEditId = Number(work.id); workEditOpen = true"
                >
                  Edit work
                </row-action>
                <row-action
                  v-if="state.book.works.length > 1"
                  :icon="mdiLinkOff"
                  color="error"
                  data-test="remove-work"
                  @click="removeWorkTarget = work"
                >
                  Remove from book
                </row-action>
              </div>
              <div
                v-if="work.synopsis"
                class="mt-2"
                data-test="work-synopsis"
              >
                <p class="text-pre-wrap">
                  {{ work.synopsis.text }}
                </p>
                <div class="text-body-small">
                  {{ synopsisSource(work.synopsis) }}
                </div>
              </div>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title class="d-flex flex-wrap align-center ga-2 text-wrap">
          <span>Editions &amp; copies</span>
          <v-spacer />
          <span
            class="card-count text-medium-emphasis"
            data-test="editions-summary"
          >{{ editionsSummary(state.book) }}</span>
        </v-card-title>
        <v-card-text>
          <p
            v-if="!state.book.editions.length"
            class="text-body-medium"
          >
            No editions recorded yet.
          </p>
          <div
            v-for="(edition, index) in state.book.editions"
            :key="edition.id"
            data-test="edition"
          >
            <v-divider
              v-if="index > 0"
              class="my-3"
            />
            <div class="d-flex flex-wrap align-center ga-2">
              <v-chip
                size="small"
                variant="outlined"
              >
                {{ edition.formatDisplay }}
              </v-chip>
              <span
                v-if="edition.editionNumber"
                class="text-body-medium"
              >{{ ordinalEdition(Number(edition.editionNumber)) }}</span>
              <span class="text-body-medium">{{ edition.isbn ?? 'no ISBN' }}</span>
              <row-action
                :icon="mdiPencil"
                data-test="edit-edition"
                @click="editionEditId = Number(edition.id); editionEditOpen = true"
              >
                Edit
              </row-action>
              <row-action
                :icon="mdiCamera"
                data-test="edition-photo"
                @click="coverEditionId = Number(edition.id); coverOpen = true"
              >
                {{ edition.coverUrl ? 'Replace photo' : 'Upload photo' }}
              </row-action>
            </div>
            <div class="d-flex ga-3 mt-2">
              <book-cover
                v-if="edition.coverUrl"
                :src="edition.coverUrl"
                :width="48"
              />
              <div>
                <div
                  v-if="edition.publisher"
                  class="text-body-medium"
                >
                  Publisher: {{ edition.publisher }}
                </div>
                <div
                  v-if="edition.datePrintedDisplay"
                  class="text-body-medium"
                >
                  Printed: {{ edition.datePrintedDisplay }}
                </div>
                <v-chip
                  v-if="edition.coverUrl && edition.isUserSupplied"
                  size="small"
                  color="info"
                  variant="text"
                >
                  your photo
                </v-chip>
              </div>
            </div>

            <EditionImagesStrip
              :edition-id="Number(edition.id)"
              :images="edition.images"
              :copies="imageCopies(edition.copies)"
              :reloading="refreshing > 0"
              :client="client"
              @changed="load(true)"
            />

            <v-btn
              :append-icon="expandedEditions.has(Number(edition.id)) ? mdiChevronUp : mdiChevronDown"
              :aria-expanded="expandedEditions.has(Number(edition.id))"
              variant="text"
              size="small"
              class="mt-1 row-toggle"
              data-test="copies-toggle"
              @click="toggleEdition(Number(edition.id))"
            >
              {{ copiesToggleLabel(edition) }}
            </v-btn>

            <div
              v-if="expandedEditions.has(Number(edition.id))"
              data-test="edition-copies"
            >
              <div class="mt-2">
                <template
                  v-for="copy in edition.copies"
                  :key="copy.id"
                >
                  <div
                    v-if="isOwned(copy)"
                    class="mb-2"
                    data-test="copy"
                  >
                    <div class="text-body-medium">
                      <strong>Copy {{ ownedNumber(edition.copies, copy) }}</strong>
                      <v-chip
                        v-if="copy.label"
                        size="x-small"
                        variant="outlined"
                        class="ml-2"
                      >
                        {{ copy.label }}
                      </v-chip>
                    </div>
                    <div class="text-body-medium">
                      {{ splitWords(copy.condition) }}
                    </div>
                    <div class="d-flex flex-wrap ga-1">
                      <row-action
                        :icon="mdiPencil"
                        data-test="edit-copy"
                        @click="openCopyDialog(Number(edition.id), Number(copy.id))"
                      >
                        Edit
                      </row-action>
                      <row-action
                        v-if="!copy.openLoan"
                        :icon="mdiTrayArrowUp"
                        color="primary"
                        data-test="lend-copy"
                        @click="openLendDialog(Number(copy.id))"
                      >
                        Lend
                      </row-action>
                      <row-action
                        :icon="mdiArchive"
                        color="error"
                        :disabled="!!copy.openLoan"
                        data-test="remove-copy"
                        @click="openRemoveDialog(Number(copy.id), `Copy ${ownedNumber(edition.copies, copy)}`)"
                      >
                        Remove
                      </row-action>
                    </div>
                    <div
                      v-if="copy.dateAcquired"
                      class="text-body-small text-pre-wrap"
                    >
                      Acquired {{ formatDay(copy.dateAcquired) }}
                    </div>
                    <div
                      v-if="copy.notes"
                      class="text-body-small text-pre-wrap"
                    >
                      {{ copy.notes }}
                    </div>
                    <div
                      v-if="copy.openLoan"
                      data-test="loan"
                    >
                      <div class="text-body-medium">
                        Lent to <strong>{{ copy.openLoan.borrowerName }}</strong> since {{ formatDay(copy.openLoan.lentOn) }}
                      </div>
                      <div
                        v-if="isOverdue(copy.openLoan.dueOn, today)"
                        class="text-body-small text-error"
                      >
                        overdue, due {{ formatDay(copy.openLoan.dueOn!) }}
                      </div>
                      <div
                        v-else
                        class="text-body-small text-pre-wrap"
                      >
                        {{ copy.openLoan.dueOn ? `due ${formatDay(copy.openLoan.dueOn)}` : 'no return date' }}
                      </div>
                      <row-action
                        :icon="mdiKeyboardReturn"
                        color="primary"
                        :disabled="returning"
                        data-test="return-loan"
                        @click="returnLoan(Number(copy.openLoan.loanId))"
                      >
                        Mark returned
                      </row-action>
                    </div>
                  </div>
                </template>
              </div>

              <div
                v-if="edition.copies.some((c) => !isOwned(c))"
                class="mt-2"
                data-test="removed-copies"
              >
                <div class="text-body-small text-primary">
                  Removed copies
                </div>
                <template
                  v-for="copy in edition.copies"
                  :key="copy.id"
                >
                  <div
                    v-if="!isOwned(copy)"
                    class="mb-2"
                    data-test="removed-copy"
                  >
                    <div class="text-body-medium">
                      {{ splitWords(copy.condition) }}<template v-if="copy.label">
                        ({{ copy.label }})
                      </template>
                    </div>
                    <div class="text-body-medium text-warning">
                      Removed: {{ removalLabel(copy.disposition ?? 'Owned', copy.removedOn) }}
                    </div>
                    <div
                      v-if="copy.removalNote"
                      class="text-body-small text-pre-wrap"
                    >
                      {{ copy.removalNote }}
                    </div>
                    <div class="d-flex flex-wrap ga-1">
                      <row-action
                        :icon="mdiRestore"
                        color="primary"
                        data-test="restore-copy"
                        @click="restoreCopy(Number(copy.id))"
                      >
                        Restore
                      </row-action>
                      <row-action
                        :icon="mdiPencil"
                        data-test="edit-removed-copy"
                        @click="openCopyDialog(Number(edition.id), Number(copy.id))"
                      >
                        Edit
                      </row-action>
                    </div>
                  </div>
                </template>
              </div>
              <row-action
                :icon="mdiPlus"
                data-test="add-copy"
                @click="openCopyDialog(Number(edition.id))"
              >
                Add copy
              </row-action>
            </div>
          </div>
          <v-btn
            :prepend-icon="mdiPlus"
            size="small"
            variant="outlined"
            color="primary"
            class="mt-2"
            data-test="add-edition"
            @click="editionAddOpen = true"
          >
            Add edition
          </v-btn>
        </v-card-text>
      </v-card>

      <div class="d-flex flex-wrap ga-2">
        <v-btn
          :prepend-icon="mdiPencil"
          variant="outlined"
          color="primary"
          data-test="edit-details"
          @click="editOpen = true"
        >
          Edit details
        </v-btn>
        <v-btn
          :prepend-icon="mdiDeleteOutline"
          color="error"
          variant="outlined"
          data-test="delete-book"
          @click="deleteError = ''; deleteOpen = true"
        >
          Delete book
        </v-btn>
        <v-btn
          :to="{ name: 'library' }"
          variant="text"
          data-test="library-link"
        >
          Library
        </v-btn>
      </div>

      <BookEditDialog
        v-model="editOpen"
        :book-id="bookId()"
        :client="client"
        @saved="load(true)"
      />

      <WorkEditDialog
        v-if="workEditId !== null"
        :key="workEditId"
        v-model="workEditOpen"
        :work-id="workEditId"
        :client="client"
        @saved="load(true)"
      />

      <AddWorkDialog
        v-model="addWorkOpen"
        :book-id="bookId()"
        :client="client"
        @saved="onWorkSaved"
      />

      <AddMultipleWorksDialog
        v-model="addMultipleOpen"
        :book-id="bookId()"
        :client="client"
        @saved="onWorksAdded"
      />

      <ContentsDialog
        v-model="contentsOpen"
        :book-id="bookId()"
        :work-titles="state.book.works.map((w) => w.title)"
        :suggested-author="suggestedContentsAuthor"
        :client="client"
        @saved="onContentsSaved"
      />

      <ReorderWorksDialog
        v-model="reorderOpen"
        :book-id="bookId()"
        :works="state.book.works.map((w) => ({ id: Number(w.id), title: w.title }))"
        :client="client"
        @saved="load(true)"
      />

      <v-dialog
        :model-value="removeWorkTarget !== null"
        max-width="460"
        :persistent="removingWork"
        @update:model-value="removeWorkTarget = null"
      >
        <v-card data-test="remove-work-dialog">
          <DialogTitle
            :disabled="removingWork"
            @close="removeWorkTarget = null"
          >
            Remove this work?
          </DialogTitle>
          <v-card-text>
            "{{ removeWorkTarget?.title }}" will be detached from this book. If it's not attached to any other book, it'll be deleted.
          </v-card-text>
          <v-card-actions>
            <v-spacer />
            <v-btn
              :disabled="removingWork"
              data-test="remove-work-cancel"
              @click="removeWorkTarget = null"
            >
              Cancel
            </v-btn>
            <v-btn
              color="error"
              :loading="removingWork"
              data-test="remove-work-confirm"
              @click="removeWork"
            >
              Remove
            </v-btn>
          </v-card-actions>
        </v-card>
      </v-dialog>

      <EditionEditDialog
        v-model="editionAddOpen"
        :book-id="bookId()"
        :client="client"
        @saved="onEditionSaved"
      />

      <EditionEditDialog
        v-if="editionEditId !== null"
        :key="editionEditId"
        v-model="editionEditOpen"
        :book-id="bookId()"
        :edition-id="editionEditId"
        :client="client"
        @saved="onEditionSaved"
      />

      <EditionCoverDialog
        v-if="coverEditionId !== null"
        :key="coverEditionId"
        v-model="coverOpen"
        :edition-id="coverEditionId"
        :client="client"
        @uploaded="load(true)"
      />

      <CopyEditDialog
        v-if="copyEditionId !== null"
        :key="`${copyEditionId}-${copyEditId ?? 'new'}`"
        v-model="copyOpen"
        :edition-id="copyEditionId"
        :copy-id="copyEditId"
        :client="client"
        @saved="load(true)"
      />

      <LendDialog
        v-if="lendSeedId !== null"
        :key="lendSeedId"
        v-model="lendOpen"
        :copies="lendableCopies(state.book)"
        :initial-copy-id="lendSeedId"
        :book-id="bookId()"
        :book-title="state.book.title"
        searchable
        :client="client"
        @lent="onLent"
      />

      <RemoveCopyDialog
        v-if="removeCopyId !== null"
        :key="removeCopyId"
        v-model="removeOpen"
        :copy-id="removeCopyId"
        :copy-label="removeCopyLabel"
        :client="client"
        @removed="onRemoved"
      />

      <v-dialog
        v-model="wishlistOpen"
        max-width="460"
        :persistent="wishlistAdding"
      >
        <v-card data-test="wishlist-dialog">
          <DialogTitle
            :disabled="wishlistAdding"
            @close="wishlistOpen = false"
          >
            Add to wishlist?
          </DialogTitle>
          <v-card-text>
            "{{ state.book.title }}" is gone from your collection. Add it to your wishlist?
          </v-card-text>
          <v-card-actions>
            <v-spacer />
            <v-btn
              :disabled="wishlistAdding"
              data-test="wishlist-no"
              @click="wishlistOpen = false"
            >
              No thanks
            </v-btn>
            <v-btn
              color="primary"
              :loading="wishlistAdding"
              data-test="wishlist-yes"
              @click="addToWishlist"
            >
              Add to wishlist
            </v-btn>
          </v-card-actions>
        </v-card>
      </v-dialog>

      <v-dialog
        v-model="deleteOpen"
        max-width="460"
        :persistent="deleting"
      >
        <v-card data-test="delete-dialog">
          <DialogTitle
            :disabled="deleting"
            @close="deleteOpen = false"
          >
            Delete this book?
          </DialogTitle>
          <v-card-text>
            <v-alert
              v-if="deleteError"
              type="error"
              density="compact"
              class="mb-4"
              data-test="delete-error"
            >
              {{ deleteError }}
            </v-alert>
            "{{ state.book.title }}" and all its editions, copies, and exclusive works will be removed. This can't be undone.
          </v-card-text>
          <v-card-actions>
            <v-spacer />
            <v-btn
              :disabled="deleting"
              data-test="delete-cancel"
              @click="deleteOpen = false"
            >
              Cancel
            </v-btn>
            <v-btn
              color="error"
              :loading="deleting"
              data-test="delete-confirm"
              @click="deleteBook"
            >
              Delete
            </v-btn>
          </v-card-actions>
        </v-card>
      </v-dialog>
    </template>
  </v-container>
</template>

<style scoped>
.header-text {
  min-width: 0;
  word-break: break-word;
}

/* The book title beside the cover is smaller than a page title: 24px, which is
   21px on a phone because the root size steps down to 14px there (Blazor's h5). */
.book-title {
  font-size: 1.5rem;
  line-height: 1.334;
}

/* Vuetify 4 has no text-body-medium class, so the count beside a card title sets its
   own small size; it sits grey at the right. */
.card-count {
  font-size: 0.875rem;
  font-weight: 400;
  line-height: 1.43;
  margin-inline-start: auto;
}

.work-row {
  background: none;
  border: 0;
  padding: 0;
  cursor: pointer;
  color: inherit;
}

.work-row-text {
  min-width: 0;
  word-break: break-word;
}

/* The copies toggle is tapped like a row action, so it gets the same 44px. */
@media (pointer: coarse) {
  .row-toggle {
    min-height: 44px;
  }
}
</style>
