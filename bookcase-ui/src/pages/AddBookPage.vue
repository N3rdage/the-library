<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, shallowRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import IsbnScanDialog from '../scan/IsbnScanDialog.vue';
import HelpButton from './HelpButton.vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { clearDraft, loadDraft, saveDraft } from '../drafts/draftStore';
import {
  categoryItems,
  conditionItems,
  contributorRoles,
  draftJson,
  emptyForm,
  formatItems,
  looksLikeIsbn,
  normaliseIsbn,
  placeholderOrder,
  placeServerErrors,
  ratings,
  statuses,
  toFillRequest,
  toRequest,
  validateForm,
  withRowIds,
  type AddBookForm,
  type Contributor,
  type FieldErrors,
  type FormField,
  type RowErrors,
  type WorkSearchResult,
} from './addBookRules';
import {
  allCataloguesFailed,
  applyCandidate,
  fillBlanks,
  formFromLookup,
  missingCataloguesNote,
  type BookSearchCandidate,
  type CatalogueStatus,
} from './lookupMapping';
import {
  formFromPhoto,
  formFromReading,
  maxPhotos,
  noPhotos,
  photosLostMessage,
  rankCandidates,
  readPhotos,
  readingSummary,
  restorePhotos,
  uploadCoverAfterSave,
  type PhotoLookup,
  type StoredPhotos,
} from './photoLookup';
import { resizeToJpeg } from '../photos/resizeJpeg';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import CoverCropDialog from '../photos/CoverCropDialog.vue';
import KeepPhotosPicker from './KeepPhotosPicker.vue';
import { keepPhotosAfterSave } from './keptPhotos';
import type { CropBox, QuarterTurns } from '../photos/cropBox';
import AddBookAssistantSheet from './AddBookAssistantSheet.vue';
import CandidateRow from './CandidateRow.vue';
import CollectionRows from './CollectionRows.vue';
import DialogTitle from './DialogTitle.vue';
import GenrePicker from './GenrePicker.vue';
import RefusalNotice from './RefusalNotice.vue';
import { focusField, showRefusal as showRefusalOf, type Refusal } from './refusal';
import SeriesPicker from './SeriesPicker.vue';
import {
  applyProposals,
  assistantDraftKey,
  draftFromForm,
  newSession,
  restoreSession,
  sendTurn,
  setLocation,
  startOver,
  stillProposed,
  toStored,
  type Applied,
  type StoredConversation,
} from './addBookAssistant';
import { appHref } from './appLinks';
import { mdiOpenInNew } from '../theme/icons';
import { formPageDefaults } from '../theme/vuetify';
import type { GenrePickerOption, SeriesPickerOption } from './pickerItems';

type ExistingBookMatch = components['schemas']['ExistingBookMatch'];
type SeriesMatch = components['schemas']['SeriesMatch'];
type PlaceholderVolume = components['schemas']['PlaceholderVolume'];
type Problem = components['schemas']['HttpValidationProblemDetails'];
type TextField = 'title' | 'workTitle' | 'subtitle' | 'authors' | 'isbn' | 'publisher' | 'datePrinted' | 'firstPublished' | 'editionNumber';

const props = defineProps<{ client?: Pick<ApiClient, 'GET' | 'POST'> }>();
const route = useRoute();
const router = useRouter();

const draftKey = 'add-book';
const photosKey = 'add-book-photos';
const noLookupSignal = 'There is no signal, so the lookup could not run. Your draft is kept.';
const noSignal = 'There is no signal, so nothing was saved. Your draft is kept; save again when you are back online.';
// md is the field's width out of 12 on a desktop, so short fields share a row; a phone stacks them all.
const textFields: { key: TextField; label: string; hint?: string; md: number }[] = [
  { key: 'title', label: 'Title', hint: "For a single-work book this mirrors the work's title. For a collection it is the book's own title, such as 'Best of Christie'.", md: 12 },
  { key: 'workTitle', label: 'Work title', hint: 'Leave it blank to use the book title', md: 6 },
  { key: 'subtitle', label: 'Subtitle', md: 6 },
  { key: 'authors', label: 'Authors', hint: 'Type a name and press Enter', md: 12 },
  { key: 'isbn', label: 'ISBN', hint: '10 or 13 digits, or leave it blank', md: 12 },
  { key: 'publisher', label: 'Publisher', hint: 'Pick an existing publisher, or type a new one', md: 6 },
  { key: 'firstPublished', label: 'First published', hint: 'When the work itself was first published. Year alone is fine.', md: 6 },
  { key: 'datePrinted', label: 'Date printed', hint: '1973, 1973-10 or 1973-10-12', md: 6 },
  { key: 'editionNumber', label: 'Edition number', hint: '1 for a first edition, 2 for a second, or leave it blank', md: 6 },
];
const helpParagraphs = [
  'Type an ISBN and press Look up (or Enter) to fill the form from Open Library, then Google Books. You can edit anything before saving. Scan reads the ISBN from the barcode with the camera.',
  'Take a photo of the book, or Choose photos you already have, to read the cover or title page and suggest matching books. Press a match to see its details and press Use this book to choose it, or None of these to fill the form from the photo alone. Nothing is saved until you press Save book.',
  'For an old book with no ISBN, search by title and author, and press a candidate to see its details, then Use this book to fill the form. You still enter the format, print date and publisher yourself.',
  'For a compendium, turn on This is a collection (several works in one book). Each row is then one work, for example one story in an anthology.',
];
const collectionFields: TextField[] = ['workTitle', 'subtitle', 'authors', 'firstPublished'];

const form = reactive<AddBookForm>(emptyForm());
// A collection's works carry the subtitle, the authors and the first-published date,
// so the book has none of them.
const visibleFields = computed(() =>
  form.isCollection ? textFields.filter((field) => !collectionFields.includes(field.key)) : textFields,
);
const detailFields = computed(() => visibleFields.value.filter((field) => field.key !== 'isbn'));
const isbnField = textFields.find((field) => field.key === 'isbn')!;
const fieldErrors = ref<FieldErrors>({});
const rowErrors = ref<RowErrors>({});
const generalErrors = ref<string[]>([]);
const notice = ref<{ kind: 'success' | 'info' | 'error'; text: string } | null>(null);
// The book just saved, linked from the saved message until the next lookup or edit.
const savedBookId = ref<number | null>(null);
const helping = ref(false);
// Kept out of the form so it survives the clear after a save and stays out of the draft.
const addAnother = ref(false);
const contributorName = ref('');
const contributorRole = ref<Contributor['role']>('Editor');
const confirmingCancel = ref(false);
const restoredAt = ref<string | null>(null);
const existing = ref<ExistingBookMatch | null>(null);
const busy = ref(false);
const scanning = ref(false);
const candidates = ref<BookSearchCandidate[]>([]);
const openCandidate = ref<string | null>(null);
// Which catalogues the last search asked, by whether they answered; null before one.
const catalogues = ref<CatalogueStatus | null>(null);
const cataloguesDown = computed(() => allCataloguesFailed(catalogues.value));
const cataloguesMissing = computed(() => missingCataloguesNote(catalogues.value));

function candidateKey(candidate: BookSearchCandidate): string {
  return candidate.editionKey ?? candidate.workKey;
}

function toggleCandidate(candidate: BookSearchCandidate) {
  const key = candidateKey(candidate);
  openCandidate.value = openCandidate.value === key ? null : key;
}
const seriesSuggestion = ref<SeriesMatch | null>(null);
// Replaced whole on every change: the draft store copies it, and a Blob must
// reach IndexedDB as itself, not behind a reactive proxy.
const photos = shallowRef<StoredPhotos>(noPhotos);
const cropping = ref(false);
const coverToCrop = shallowRef<Blob | null>(null);
const seriesOptions = ref<SeriesPickerOption[]>([]);
const genreOptions = ref<GenrePickerOption[]>([]);
const publisherOptions = ref<string[]>([]);
const seriesUnavailable = ref(false);
const genresUnavailable = ref(false);
const photoFound = ref<PhotoLookup | null>(null);
const subjectGenres = ref<components['schemas']['SubjectGenres'][]>([]);
const yearAnswer = ref('');
const formatAnswer = ref<AddBookForm['format'] | null>(null);
// Each pick asks for its own series suggestion; an answer that arrives after a
// later pick, or after the messages were cleared, is dropped.
let latestPick = 0;
// The placeholder the chosen series has at the chosen order, and whether Save
// fills that book in. A different series or order drops both, and an answer
// that arrives after such a change is dropped like a stale series suggestion.
const placeholder = ref<PlaceholderVolume | null>(null);
const fillingPlaceholder = ref(false);
let latestPlaceholderAsk = 0;
// The same guard for the photo re-rank: only the newest request may answer.
let latestRerank = 0;

// The Add book assistant: shown when Anthropic is a provider and the route has not
// answered 503. `proposed` holds the fields it filled that the user has not touched.
const assistant = reactive(newSession());
const assistantOpen = ref(false);
const anthropicAvailable = ref(false);
const proposed = ref<Applied>({});
const assistantShown = computed(() => anthropicAvailable.value && assistant.available);

const blankDraft = draftJson(emptyForm());
let lastSeen = blankDraft;

function api() {
  return props.client ?? getApiClient();
}

watch(form, () => {
  const now = draftJson(form);
  if (now === lastSeen) return;
  lastSeen = now;
  // The parsed copy holds no reactive proxies, which IndexedDB cannot store.
  void (now === blankDraft ? clearDraft(draftKey) : saveDraft(draftKey, JSON.parse(now)));
});

watch(form, () => (proposed.value = stillProposed(form, proposed.value)), { deep: true });

function isProposed(field: string): boolean {
  return field in proposed.value;
}

async function saveConversation() {
  await (assistant.messages.length === 0 ? clearDraft(assistantDraftKey) : saveDraft(assistantDraftKey, toStored(assistant)));
}

async function askAssistant(message: string) {
  if (await sendTurn(api(), assistant, message, draftFromForm(form, genreOptions.value), photos.value.lookup)) await saveConversation();
}

async function useProposals() {
  proposed.value = { ...proposed.value, ...applyProposals(form, assistant.proposals, genreOptions.value) };
  assistant.proposals = [];
  assistantOpen.value = false;
  await saveConversation();
}

async function dismissProposal(field: string) {
  assistant.proposals = assistant.proposals.filter((change) => change.field !== field);
  await saveConversation();
}

async function dismissAllProposals() {
  assistant.proposals = [];
  await saveConversation();
}

async function dropProposedCover() {
  assistant.cover = null;
  await saveConversation();
}

async function dropProposedCrop() {
  assistant.crop = null;
  await saveConversation();
}

async function dropProposedSet() {
  assistant.set = null;
  await saveConversation();
}

// A yes puts the cover where the lookup's found cover goes, and the crop where
// the user's own cropped cover photo goes, so save treats each as it already does.
async function useProposedCover() {
  if (assistant.cover) form.coverUrl = assistant.cover.url;
  await dropProposedCover();
}

// Opens Add a set filled in. The draft is kept, and nothing is saved there until
// the person presses its own button.
async function openProposedSet() {
  if (!assistant.set) return;
  const where = setLocation(assistant.set);
  assistant.set = null;
  // Saved beside the navigation, so a slow save does not hold the page back.
  const saved = saveConversation();
  await router.push(where);
  await saved;
}

async function useProposedCrop(blob: Blob) {
  croppedCover(blob);
  await dropProposedCrop();
}

// Adjust by hand opens the crop dialog on the conversation's photo at the
// assistant's box. It is its own instance, so the cover photo's dialog keeps
// starting from the full image. Cancelling leaves the waiting crop in place.
const adjusting = ref(false);
const adjustPhoto = shallowRef<Blob | null>(null);
const adjustBox = ref<CropBox | undefined>(undefined);
const adjustTurns = ref<QuarterTurns>(0);

function adjustProposedCrop(photo: Blob, box: CropBox, quarterTurns: QuarterTurns) {
  adjustPhoto.value = photo;
  adjustBox.value = box;
  adjustTurns.value = quarterTurns;
  adjusting.value = true;
}

async function restartConversation() {
  startOver(assistant);
  await clearDraft(assistantDraftKey);
}

// The photos shown: those still staged for the lookup, then any kept ones the
// lookup has since let go of, so a kept photo can still be unticked.
const shown = computed(() => {
  const { lookup, kept } = photos.value;
  return [...lookup, ...kept.map((one) => one.photo).filter((blob) => !lookup.includes(blob))];
});

// One object URL per shown photo, made when it is added and revoked when it goes.
const thumbnails = shallowRef<{ blob: Blob; url: string }[]>([]);

watch(
  shown,
  (now) => {
    const before = new Map(thumbnails.value.map((thumbnail) => [thumbnail.blob, thumbnail]));
    thumbnails.value = now.map((blob) => before.get(blob) ?? { blob, url: URL.createObjectURL(blob) });
    before.forEach(({ blob, url }) => now.includes(blob) || URL.revokeObjectURL(url));
  },
  { immediate: true },
);

const lookupThumbnails = computed(() => thumbnails.value.slice(0, photos.value.lookup.length));
const keptPhotos = computed({
  get: () => photos.value.kept,
  set: (kept) => {
    photos.value = { ...photos.value, kept };
  },
});

// The cover photo that will be saved, shown whichever way it arrived; one object
// URL per blob, revoked when the blob changes or goes.
const coverPreview = shallowRef<string | null>(null);

watch(
  () => photos.value.cover,
  (blob) => {
    if (coverPreview.value) URL.revokeObjectURL(coverPreview.value);
    coverPreview.value = blob ? URL.createObjectURL(blob) : null;
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  thumbnails.value.forEach(({ url }) => URL.revokeObjectURL(url));
  if (coverPreview.value) URL.revokeObjectURL(coverPreview.value);
});

const formEl = ref<HTMLFormElement | null>(null);
// Each field that can carry a message, in form order: its name in the summary and
// the data-test of its input ('' where the field is part of a picker).
const fieldTargets: [FormField, string, string][] = [
  ['isbn', 'ISBN', 'isbn'],
  ['title', 'Title', 'title'],
  ['workTitle', 'Work title', 'workTitle'],
  ['subtitle', 'Subtitle', 'subtitle'],
  ['authors', 'Authors', 'authors'],
  ['publisher', 'Publisher', 'publisher'],
  ['firstPublished', 'First published', 'firstPublished'],
  ['datePrinted', 'Date printed', 'datePrinted'],
  ['editionNumber', 'Edition number', 'editionNumber'],
  ['synopsis', 'Synopsis', 'synopsis'],
  ['format', 'Format', 'format'],
  ['category', 'Category', 'category'],
  ['coverUrl', 'Default cover URL', 'default-cover-url'],
  ['editionCoverUrl', 'Edition cover URL', 'edition-cover-url'],
  ['genreIds', 'Genres', ''],
  ['seriesName', 'Series', ''],
  ['seriesOrder', 'Series order', ''],
  ['status', 'Status', 'status'],
  ['rating', 'Rating', 'rating'],
  ['copyCondition', 'Condition', 'copyCondition'],
  ['notes', 'Notes', 'notes'],
];

// What a refused save or fill-in tells the user beside the Save button.
const refusals = computed(() => {
  const found: Refusal[] = [];
  for (const [key, label, target] of fieldTargets) {
    const message = fieldErrors.value[key];
    if (message) found.push({ label, message, target });
  }
  Object.values(rowErrors.value).forEach((row) =>
    Object.values(row).forEach((message) => found.push({ label: 'the works', message, target: null })),
  );
  generalErrors.value.forEach((message) => found.push({ label: null, message, target: null }));
  return found;
});

const showRefusal = () => showRefusalOf(formEl.value, refusals.value);

watch(photos, (now) => {
  const empty = now.lookup.length === 0 && now.cover === null && now.kept.length === 0;
  void (empty ? clearDraft(photosKey) : saveDraft(photosKey, { lookup: [...now.lookup], cover: now.cover, kept: [...now.kept] }));
});

// The pickers are optional: without a signal they stay disabled and Save works.
async function loadOptions() {
  try {
    const { data } = await api().GET('/api/ai/providers');
    anthropicAvailable.value = data?.providers.includes('Anthropic') ?? false;
  } catch {
    anthropicAvailable.value = false;
  }
  try {
    const { data } = await api().GET('/api/series/options');
    if (data) seriesOptions.value = data;
    else seriesUnavailable.value = true;
  } catch {
    seriesUnavailable.value = true;
  }
  try {
    const { data } = await api().GET('/api/genres/options');
    if (data) genreOptions.value = data;
    else genresUnavailable.value = true;
  } catch {
    genresUnavailable.value = true;
  }
  try {
    const { data } = await api().GET('/api/publishers/options');
    if (data) publisherOptions.value = data.map((option) => option.name);
  } catch {
    // Without the list the Publisher field still takes free text.
  }
}

onMounted(loadOptions);

async function restoreDrafts() {
  const storedPhotos = await loadDraft<StoredPhotos>(photosKey);
  if (storedPhotos) {
    const restored = restorePhotos(storedPhotos.value);
    if (restored.lost) {
      notice.value = { kind: 'error', text: photosLostMessage };
      // Said once: the unusable draft would otherwise bring the message back on every visit.
      await clearDraft(photosKey);
    } else photos.value = restored.photos;
  }
  const storedConversation = (await loadDraft<StoredConversation>(assistantDraftKey))?.value;
  // A turn that beat the load stays, as typing does below.
  if (assistant.messages.length === 0 && !assistant.sending) restoreSession(assistant, storedConversation);
  const draft = await loadDraft<AddBookForm>(draftKey);
  // Typing that beat the load stays; the watcher saves it as the draft.
  if (!draft || draftJson(form) !== blankDraft) return;
  // A draft saved before several authors were allowed holds one author as text.
  const { author, ...saved } = draft.value as AddBookForm & { author?: string };
  Object.assign(form, emptyForm(), saved);
  if (author && !saved.authors) form.authors = [author];
  form.rows = withRowIds(form.rows);
  lastSeen = draftJson(form);
  restoredAt.value = new Date(draft.savedAt).toLocaleString();
}

// An ISBN in the address (from the Bookshop page) starts a new book. A draft in
// progress is left alone, and the page offers to start the new book instead,
// so one book's lookup is never mixed into another's draft.
const pendingIsbn = ref<string | null>(null);

async function startWithIsbn(isbn: string) {
  pendingIsbn.value = null;
  form.isbn = isbn;
  await lookUpIsbn();
}

async function discardForIsbn() {
  const isbn = pendingIsbn.value;
  await discard();
  if (isbn) await startWithIsbn(isbn);
}

onMounted(async () => {
  await restoreDrafts();
  const isbn = route.query.isbn;
  if (typeof isbn !== 'string' || !looksLikeIsbn(isbn)) return;
  if (!touched.value) await startWithIsbn(isbn);
  else pendingIsbn.value = isbn;
});

function clearMessages() {
  fieldErrors.value = {};
  rowErrors.value = {};
  generalErrors.value = [];
  notice.value = null;
  savedBookId.value = null;
  existing.value = null;
  candidates.value = [];
  catalogues.value = null;
  seriesSuggestion.value = null;
  photoFound.value = null;
  latestPick++;
  latestRerank++;
}

async function discard() {
  await clearDraft(draftKey);
  await clearDraft(photosKey);
  await restartConversation();
  proposed.value = {};
  photos.value = noPhotos;
  yearAnswer.value = '';
  formatAnswer.value = null;
  pendingIsbn.value = null;
  contributorName.value = '';
  Object.assign(form, emptyForm());
  subjectGenres.value = [];
  lastSeen = blankDraft;
  restoredAt.value = null;
  clearMessages();
}

async function finish(text: string, bookId: number | null = null) {
  await discard();
  notice.value = { kind: 'success', text };
  savedBookId.value = bookId;
}

const touched = computed(
  () =>
    draftJson(form) !== blankDraft || photos.value.lookup.length > 0 || photos.value.cover !== null || photos.value.kept.length > 0,
);

function addContributor() {
  const name = contributorName.value.trim();
  if (name === '') return;
  form.contributors.push({ name, role: contributorRole.value });
  contributorName.value = '';
}

async function cancel() {
  confirmingCancel.value = false;
  await discard();
}

function askCancel() {
  if (touched.value) confirmingCancel.value = true;
  else void discard();
}

// The server's 409 carries only a reason. When the ISBN is already in the
// library, the same lookup the Blazor page uses says which edition it is.
async function findExisting(isbn: string) {
  try {
    const { data } = await api().GET('/api/lookups/isbn/{isbn}', { params: { path: { isbn } } });
    existing.value = data?.existing ?? null;
  } catch {
    existing.value = null;
  }
}

// Genres a lookup's subjects fit join the picked ones; a genre the user took
// off stays off, because this runs only when a lookup is applied.
function addGenres(ids: (number | string)[]) {
  for (const id of ids.map(Number)) if (!form.genreIds.includes(id)) form.genreIds.push(id);
}

async function lookUpIsbn() {
  if (busy.value) return;
  clearMessages();
  if (!looksLikeIsbn(form.isbn)) {
    fieldErrors.value = { isbn: 'Enter a valid 10- or 13-digit ISBN to look up.' };
    return;
  }
  busy.value = true;
  subjectGenres.value = [];
  try {
    const { data, error, response } = await api().GET('/api/lookups/isbn/{isbn}', {
      params: { path: { isbn: normaliseIsbn(form.isbn) } },
    });
    if (data) {
      existing.value = data.existing;
      subjectGenres.value = data.subjectGenres;
      if (data.match) {
        fillBlanks(form, formFromLookup(data.match));
        addGenres(data.matchedGenreIds);
        notice.value = { kind: 'info', text: `Prefilled from ${data.match.source}. Edit anything before saving.` };
      }
      seriesSuggestion.value = data.seriesSuggestion;
    } else if (response.status === 404) {
      notice.value = { kind: 'info', text: 'No book found for that ISBN. You can fill the form in by hand.' };
    } else if (response.status === 400) {
      fieldErrors.value = { isbn: Object.values((error as Problem).errors ?? {}).flat().join(' ') };
    } else {
      notice.value = { kind: 'error', text: `The server answered ${response.status}. Your draft is kept.` };
    }
  } catch {
    notice.value = { kind: 'error', text: noLookupSignal };
  } finally {
    busy.value = false;
  }
}

async function scanned(isbn: string) {
  scanning.value = false;
  form.isbn = isbn;
  await lookUpIsbn();
}

async function searchByTitle() {
  if (busy.value) return;
  clearMessages();
  if (form.title.trim() === '' && form.authors.length === 0) {
    notice.value = { kind: 'info', text: 'Enter a title or an author to search for.' };
    return;
  }
  busy.value = true;
  try {
    const { data, response } = await api().GET('/api/lookups/search', {
      params: { query: { title: form.title.trim(), author: form.authors[0] ?? '' } },
    });
    candidates.value = data?.candidates ?? [];
    openCandidate.value = null;
    if (!data) notice.value = { kind: 'error', text: `The server answered ${response.status}. Your draft is kept.` };
    else {
      catalogues.value = { answered: data.answeredCatalogues, failed: data.failedCatalogues };
      if (data.candidates.length === 0 && !cataloguesDown.value) {
        notice.value = { kind: 'info', text: 'No matching books were found.' };
      }
    }
  } catch {
    notice.value = { kind: 'error', text: noLookupSignal };
  } finally {
    busy.value = false;
  }
}

async function pick(candidate: BookSearchCandidate) {
  const thisPick = ++latestPick;
  const found = photoFound.value;
  if (found) fillBlanks(form, formFromPhoto(found.hints, photoAnswers()));
  applyCandidate(form, candidate);
  if (found) finishPhotoMatch(found);
  const check = candidate.isEdition
    ? 'Check the details against the book in hand.'
    : 'Fill in format, exact print date, and publisher from the book in hand.';
  notice.value ??= { kind: 'info', text: `Prefilled from ${candidate.source}. ${check}` };
  candidates.value = [];
  catalogues.value = null;
  seriesSuggestion.value = null;
  let suggestion: SeriesMatch | null = null;
  try {
    const { data } = await api().GET('/api/lookups/series-suggestion', {
      params: { query: { title: candidate.title ?? '', author: candidate.author ?? '' } },
    });
    suggestion = data ?? null;
  } catch {
    suggestion = null;
  }
  if (thisPick === latestPick) seriesSuggestion.value = suggestion;
}

function photoAnswers() {
  const year = yearAnswer.value.trim();
  return { year: /^\d{4}$/.test(year) ? Number(year) : null, format: formatAnswer.value };
}

// The form is filled by now. With no cover photo chosen and no cover found, the
// first staged photo becomes the cover and uploads on save; a cover photo the user
// already chose stays. Photos ticked to keep stay too, for the save. A reference
// work gets the Reference status and its genre.
function finishPhotoMatch(found: PhotoLookup) {
  const cover = photos.value.cover ?? (form.coverUrl.trim() === '' ? (photos.value.lookup[0] ?? null) : null);
  photos.value = { ...photos.value, lookup: [], cover };
  photoFound.value = null;
  candidates.value = [];
  catalogues.value = null;
  yearAnswer.value = '';
  formatAnswer.value = null;
  if (found.reading.isReferenceWork) {
    form.status = 'Reference';
  }
  if (!form.isCollection) addGenres(found.referenceGenreIds);
}

function useReading(found: PhotoLookup) {
  fillBlanks(form, formFromReading(found.reading, photoAnswers(), form.isCollection));
  finishPhotoMatch(found);
  notice.value = { kind: 'info', text: 'Prefilled from the photo. Review the form, then save.' };
}

// Cancel drops the match and the staged photos, as the Blazor page does.
function dismissPhotoMatch() {
  clearMessages();
  yearAnswer.value = '';
  formatAnswer.value = null;
  photos.value = { ...photos.value, lookup: [], kept: [] };
}

function removePhoto(blob: Blob) {
  photos.value = {
    ...photos.value,
    lookup: photos.value.lookup.filter((photo) => photo !== blob),
    kept: photos.value.kept.filter((one) => one.photo !== blob),
  };
}

async function resizeAll(files: FileList | null): Promise<Blob[] | null> {
  try {
    return await Promise.all(Array.from(files ?? []).map((file) => resizeToJpeg(file)));
  } catch {
    notice.value = { kind: 'error', text: 'That photo could not be prepared. Try another one.' };
    return null;
  }
}

async function choseLookupPhotos(event: Event) {
  const input = event.target as HTMLInputElement;
  const resized = await resizeAll(input.files);
  input.value = '';
  if (resized) addLookupPhotos(resized);
}

// Ready photos, from chosen files or the in-page camera, join the list up to the limit.
function addLookupPhotos(ready: Blob[]) {
  const room = maxPhotos - photos.value.lookup.length;
  photos.value = { ...photos.value, lookup: [...photos.value.lookup, ...ready.slice(0, room)] };
  if (ready.length > room) notice.value = { kind: 'info', text: `Up to ${maxPhotos} photos can be read at once.` };
}

async function choseCover(event: Event) {
  const input = event.target as HTMLInputElement;
  const resized = await resizeAll(input.files);
  input.value = '';
  if (resized?.[0]) cropCover(resized[0]);
}

function cropCover(ready: Blob) {
  coverToCrop.value = ready;
  cropping.value = true;
}

// Cancelling the crop leaves the cover photo as it was.
function croppedCover(blob: Blob) {
  photos.value = { ...photos.value, cover: blob };
}

async function lookUpPhotos() {
  if (busy.value || photos.value.lookup.length === 0) return;
  clearMessages();
  // Answers given to the last photo's questions do not carry to this one.
  yearAnswer.value = '';
  formatAnswer.value = null;
  busy.value = true;
  try {
    const reading = await readPhotos(api(), photos.value.lookup);
    if ('failure' in reading) {
      notice.value = { kind: 'error', text: reading.failure };
      return;
    }
    const found = reading.found;
    existing.value = found.existing;
    // As on the Blazor page, a book already owned drops the photos and the cover photo.
    if (found.existing) {
      photos.value = noPhotos;
      return;
    }
    if (found.isbnMatch) {
      fillBlanks(form, { ...formFromPhoto(found.hints, photoAnswers()), ...formFromLookup(found.isbnMatch) });
      addGenres(found.isbnMatchGenreIds);
      finishPhotoMatch(found);
      notice.value = { kind: 'info', text: `Prefilled from ${found.isbnMatch.source}. Review the form, then save.` };
      return;
    }
    candidates.value = found.candidates;
    openCandidate.value = null;
    photoFound.value = found;
    catalogues.value = { answered: found.answeredCatalogues, failed: found.failedCatalogues };
    if (found.candidates.length === 0 && !cataloguesDown.value) {
      notice.value = { kind: 'info', text: 'No matches found. Choose "None of these" to fill the form from the photo.' };
    }
  } catch {
    notice.value = { kind: 'error', text: noLookupSignal };
  } finally {
    busy.value = false;
  }
}

// Asks the catalogues again. After a photo the search runs on what the photo
// already said (its hints), so the photo is not sent to the AI a second time.
async function tryCataloguesAgain() {
  const found = photoFound.value;
  if (!found) {
    await searchByTitle();
    return;
  }
  if (busy.value) return;
  busy.value = true;
  try {
    const { data, response } = await api().GET('/api/lookups/search', {
      params: { query: { title: found.hints?.title ?? '', author: found.hints?.author ?? '' } },
    });
    if (!data) {
      notice.value = { kind: 'error', text: `The server answered ${response.status}. Your draft is kept.` };
      return;
    }
    // The questions follow the server's rule for a photo response: asked only
    // when there are candidates, the year only when the photo gave none.
    const hasCandidates = data.candidates.length > 0;
    const again = {
      ...found,
      candidates: data.candidates,
      answeredCatalogues: data.answeredCatalogues,
      failedCatalogues: data.failedCatalogues,
      asksYear: hasCandidates && found.hints?.year == null,
      asksFormat: hasCandidates,
    };
    photoFound.value = again;
    catalogues.value = { answered: data.answeredCatalogues, failed: data.failedCatalogues };
    candidates.value = (await rankCandidates(api(), again, photoAnswers())) ?? data.candidates;
    openCandidate.value = null;
    notice.value = null;
  } catch {
    notice.value = { kind: 'error', text: noLookupSignal };
  } finally {
    busy.value = false;
  }
}

async function rerank() {
  const found = photoFound.value;
  if (!found) return;
  const thisRerank = ++latestRerank;
  try {
    const ranked = await rankCandidates(api(), found, photoAnswers());
    if (ranked && thisRerank === latestRerank && photoFound.value === found) candidates.value = ranked;
  } catch {
    // A failure of a request a newer one has replaced says nothing about now.
    if (thisRerank === latestRerank) notice.value = { kind: 'error', text: noLookupSignal };
  }
}

// A half-typed year says nothing new, so only a whole year (or none) re-ranks.
watch(yearAnswer, (year) => {
  if (year.trim() === '' || /^\d{4}$/.test(year.trim())) void rerank();
});
watch(formatAnswer, rerank);

// As on the Blazor page, only a series the book lookup found (one already in
// the library, or a new one) can be used; the local guesses are information.
function canUseSeries(suggestion: SeriesMatch) {
  return (suggestion.reason === 'ApiMatchExisting' || suggestion.reason === 'ApiMatchNewSeries') && !!suggestion.seriesName;
}

function dismissSeries() {
  latestPick++;
  seriesSuggestion.value = null;
}

// "Use this" fills the series picker. A new series has no id yet; the save
// creates it by name.
function useSeries(suggestion: SeriesMatch) {
  if (!canUseSeries(suggestion)) return;
  form.seriesId = suggestion.seriesId == null ? null : Number(suggestion.seriesId);
  form.seriesName = suggestion.seriesName ?? '';
  const order = suggestion.suggestedOrderDisplay ?? suggestion.suggestedOrder;
  form.seriesOrder = order == null ? '' : String(order);
  seriesSuggestion.value = null;
}

async function askPlaceholder() {
  const thisAsk = ++latestPlaceholderAsk;
  placeholder.value = null;
  fillingPlaceholder.value = false;
  const order = placeholderOrder(form);
  if (order === null) return;
  let found: PlaceholderVolume | null = null;
  try {
    const { data } = await api().GET('/api/series/{seriesId}/placeholder', {
      params: { path: { seriesId: form.seriesId! }, query: { order } },
    });
    found = data ?? null;
  } catch {
    found = null;
  }
  if (thisAsk === latestPlaceholderAsk) placeholder.value = found;
}

watch(() => [form.seriesId, form.seriesOrder, form.isCollection, form.noIsbn], askPlaceholder);

// The save the page makes once "Fill it in" is chosen: the placeholder book takes
// the form's details. A refusal (no longer a placeholder, ISBN already held) is
// shown and the draft kept; "Dismiss" goes back to adding a new book.
async function fillIn(volume: PlaceholderVolume) {
  const request = toFillRequest(form);
  const { cover, kept } = photos.value;
  const { error, response } = await api().POST('/api/books/{bookId}/fill-placeholder', {
    params: { path: { bookId: Number(volume.bookId) } },
    body: request,
  });
  if (response.ok) {
    const another = addAnother.value;
    // Filling a placeholder uploads no lookup photos, so say so rather than drop
    // the ones ticked to keep silently.
    const unused = kept.length > 0 ? ' The photos ticked to keep were not kept; add them from the book if you want them.' : '';
    await finish(`${another ? 'Filled in. Ready for the next book.' : 'Filled in.'}${unused}`, Number(volume.bookId));
    const warning = await uploadCoverAfterSave(api(), Number(volume.bookId), cover);
    if (warning) notice.value = { kind: 'error', text: `${warning}${unused}` };
    else if (!another && !unused) await router.push({ name: 'book-detail', params: { id: Number(volume.bookId) } });
  } else if (response.status === 400) {
    const placed = placeServerErrors((error as Problem).errors, form.rows);
    fieldErrors.value = placed.fields;
    generalErrors.value = placed.general;
    await showRefusal();
  } else if (response.status === 409) {
    notice.value = { kind: 'error', text: (error as Problem).detail ?? 'The placeholder could not be filled in.' };
    if (request.isbn) await findExisting(request.isbn);
  } else {
    notice.value = { kind: 'error', text: `The server answered ${response.status}. Your draft is kept.` };
  }
}

// Offered as the title of a collection row is typed; without a signal there are
// simply no suggestions and the title stays a new work.
async function searchWorks(query: string): Promise<WorkSearchResult[]> {
  try {
    const { data } = await api().GET('/api/works/search', { params: { query: { q: query } } });
    return data ?? [];
  } catch {
    return [];
  }
}

async function save() {
  if (busy.value) return;
  clearMessages();
  const invalid = validateForm(form);
  if (Object.keys(invalid).length > 0) {
    fieldErrors.value = invalid;
    await showRefusal();
    return;
  }
  const filling = fillingPlaceholder.value ? placeholder.value : null;
  if (filling && form.isbn.trim() === '') {
    fieldErrors.value = { isbn: 'Enter the ISBN to fill in the placeholder.' };
    await showRefusal();
    return;
  }
  busy.value = true;
  try {
    if (filling) {
      await fillIn(filling);
      return;
    }
    const request = toRequest(form);
    const { cover, kept } = photos.value;
    const { data, error, response } = await api().POST('/api/books', { body: request });
    if (data) {
      const saved = data.wishlistMessage ? `Saved. ${data.wishlistMessage}` : 'Saved.';
      const another = addAnother.value;
      await finish(another ? `${saved} Ready for the next book.` : saved, Number(data.bookId));
      const warning = [
        await uploadCoverAfterSave(api(), Number(data.bookId), cover),
        await keepPhotosAfterSave(api(), Number(data.bookId), kept),
      ]
        .filter(Boolean)
        .join(' ');
      if (warning) notice.value = { kind: 'error', text: warning };
      // A wishlist message is news about another page, so stay and show it.
      else if (!another && !data.wishlistMessage) await router.push({ name: 'book-detail', params: { id: Number(data.bookId) } });
    } else if (response.status === 400) {
      const placed = placeServerErrors((error as Problem).errors, form.rows);
      fieldErrors.value = placed.fields;
      rowErrors.value = placed.rows;
      generalErrors.value = placed.general;
      await showRefusal();
    } else if (response.status === 409) {
      notice.value = { kind: 'error', text: (error as Problem).detail ?? 'The book could not be saved.' };
      if (request.edition?.isbn) await findExisting(request.edition.isbn);
    } else {
      notice.value = { kind: 'error', text: `The server answered ${response.status}. Your draft is kept.` };
    }
  } catch {
    notice.value = { kind: 'error', text: noSignal };
  } finally {
    busy.value = false;
  }
}

async function addCopy(match: ExistingBookMatch) {
  busy.value = true;
  try {
    const { data, error, response } = await api().POST('/api/editions/{editionId}/copies', {
      params: { path: { editionId: Number(match.editionId) } },
      body: { condition: form.copyCondition, dateAcquired: null, notes: null, label: null },
    });
    if (data) {
      existing.value = null;
      // As on the Blazor page (Add.razor AddCopyAsync, BookAddViewModel.
      // AddCopyToExistingAsync), the copy goes onto the existing book and the
      // chosen cover photo is not uploaded. Say so rather than drop it silently.
      const unused = photos.value.cover ? ' The cover photo was not used; add it from the book if you want it.' : '';
      await finish(`Added another copy of ${match.title}.${unused}`);
      if (!addAnother.value && !unused) await router.push({ name: 'book-detail', params: { id: Number(match.bookId) } });
    } else {
      notice.value = {
        kind: 'error',
        text: (error as Problem).detail ?? `The server answered ${response.status}. Your draft is kept.`,
      };
    }
  } catch {
    notice.value = { kind: 'error', text: noSignal };
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <v-defaults-provider :defaults="formPageDefaults">
    <v-container class="add">
      <div class="add__header">
        <div class="add__heading">
          <h1 class="bc-page-title">
            Add a book
          </h1>
          <HelpButton
            title="Help: adding a book"
            @click="helping = true"
          />
        </div>
        <div class="add__tools">
          <v-btn
            to="/series/add-set"
            variant="text"
            size="small"
            data-test="add-set-link"
          >
            Adding a numbered set? Add a set
          </v-btn>
          <v-btn
            v-if="assistantShown"
            variant="outlined"
            color="primary"
            data-test="ask-assistant"
            @click="assistantOpen = true"
          >
            Ask the assistant
          </v-btn>
        </div>
      </div>

      <v-alert
        v-if="restoredAt"
        type="info"
        class="add__alert"
        data-test="draft-restored"
      >
        Draft from {{ restoredAt }} restored
        <template #append>
          <v-btn
            variant="text"
            data-test="discard-draft"
            @click="discard"
          >
            Discard
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-if="pendingIsbn"
        type="warning"
        class="add__alert"
        data-test="pending-isbn"
      >
        ISBN {{ pendingIsbn }} was not added to this draft.
        <template #append>
          <v-btn
            variant="text"
            data-test="start-with-isbn"
            @click="discardForIsbn"
          >
            Discard draft and start with it
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-if="notice"
        :type="notice.kind"
        class="add__alert"
        data-test="notice"
      >
        {{ notice.text }}
        <a
          v-if="savedBookId !== null"
          :href="appHref(`books/${savedBookId}`)"
          data-test="view-saved"
        >View it</a>
      </v-alert>

      <v-alert
        v-if="existing"
        type="warning"
        class="add__alert"
        data-test="existing"
      >
        Already in the library: {{ existing.title }} by {{ existing.authors }}
        ({{ existing.copyCount }} {{ Number(existing.copyCount) === 1 ? 'copy' : 'copies' }}).
        <template #append>
          <v-btn
            variant="text"
            :href="appHref(`books/${existing.bookId}`)"
            data-test="view-existing"
          >
            View existing book
          </v-btn>
          <v-btn
            variant="text"
            :disabled="busy"
            data-test="add-copy"
            @click="addCopy(existing)"
          >
            Add another copy
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-if="seriesSuggestion"
        type="info"
        class="add__alert"
        data-test="series-suggestion"
      >
        {{ seriesSuggestion.message }}
        <template #append>
          <v-btn
            v-if="seriesSuggestion.seriesId != null"
            variant="text"
            :href="appHref(`series/${seriesSuggestion.seriesId}`)"
            target="_blank"
            :append-icon="mdiOpenInNew"
            aria-label="View series, opens in a new tab"
            data-test="view-series"
          >
            View series
          </v-btn>
          <v-btn
            v-if="canUseSeries(seriesSuggestion)"
            variant="text"
            data-test="use-series"
            @click="useSeries(seriesSuggestion)"
          >
            Use this
          </v-btn>
          <v-btn
            variant="text"
            data-test="dismiss-series"
            @click="dismissSeries"
          >
            Dismiss
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-if="placeholder"
        type="info"
        class="add__alert"
        data-test="placeholder-prompt"
      >
        {{
          fillingPlaceholder
            ? `Saving fills in volume ${placeholder.order} (${placeholder.title}) instead of adding a new book.`
            : `You already have volume ${placeholder.order} as a placeholder: fill it in`
        }}
        <template #append>
          <v-btn
            v-if="!fillingPlaceholder"
            variant="text"
            data-test="fill-placeholder"
            @click="fillingPlaceholder = true"
          >
            Fill it in
          </v-btn>
          <v-btn
            variant="text"
            data-test="dismiss-placeholder"
            @click="placeholder = null; fillingPlaceholder = false"
          >
            {{ fillingPlaceholder ? 'Add as a new book' : 'Dismiss' }}
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-for="message in generalErrors"
        :key="message"
        type="error"
        class="add__alert"
        data-test="general-error"
      >
        {{ message }}
      </v-alert>

      <p
        v-if="photoFound"
        class="add__alert add__reading"
        data-test="photo-reading"
      >
        {{ readingSummary(photoFound.reading) }}
      </p>

      <v-alert
        v-if="cataloguesDown"
        type="warning"
        class="add__alert"
        data-test="catalogues-down"
      >
        The catalogues didn't answer. Try again.
        <template #append>
          <v-btn
            variant="text"
            :disabled="busy"
            data-test="try-again"
            @click="tryCataloguesAgain"
          >
            Try again
          </v-btn>
        </template>
      </v-alert>

      <v-alert
        v-else-if="cataloguesMissing"
        type="info"
        class="add__alert"
        data-test="catalogues-missing"
      >
        {{ cataloguesMissing }}
        <template #append>
          <v-btn
            variant="text"
            :disabled="busy"
            data-test="try-again"
            @click="tryCataloguesAgain"
          >
            Try again
          </v-btn>
        </template>
      </v-alert>

      <v-list
        v-if="candidates.length > 0"
        class="add__alert"
        data-test="candidates"
      >
        <candidate-row
          v-for="candidate in candidates"
          :key="candidateKey(candidate)"
          :candidate="candidate"
          :open="openCandidate === candidateKey(candidate)"
          @toggle="toggleCandidate(candidate)"
          @use="pick(candidate)"
        />
      </v-list>

      <form
        ref="formEl"
        novalidate
        @submit.prevent="save"
      >
        <p
          v-if="Object.keys(proposed).length > 0"
          class="add__proposed-note"
          data-test="proposed-note"
        >
          Fields tinted gold were filled in by the assistant. The tint clears when you edit the field.
        </p>
        <v-card class="bc-section">
          <h2 class="bc-section-title">
            Find the book
          </h2>
          <v-switch
            v-model="form.isCollection"
            label="This is a collection"
            hint="Several works in one book"
            data-test="collection"
          />
          <v-switch
            v-model="form.noIsbn"
            label="No ISBN (pre-1974 book)"
            data-test="no-isbn"
          />
          <v-text-field
            v-if="!form.noIsbn"
            v-model="form.isbn"
            :label="isbnField.label"
            :hint="isbnField.hint"
            :error-messages="fieldErrors.isbn"
            data-test="isbn"
          >
            <template #append-inner>
              <v-btn
                variant="text"
                color="primary"
                :disabled="busy"
                data-test="scan"
                @click="scanning = true"
              >
                Scan
              </v-btn>
              <v-btn
                variant="text"
                color="primary"
                :disabled="busy"
                data-test="look-up"
                @click="lookUpIsbn"
              >
                Look up
              </v-btn>
            </template>
          </v-text-field>
          <v-btn
            variant="outlined"
            color="primary"
            :disabled="busy"
            data-test="search"
            @click="searchByTitle"
          >
            Search by title and author
          </v-btn>
          <div
            v-if="!form.isCollection"
            class="add__photos"
            data-test="photo-lookup"
          >
            <photo-source-buttons
              test-id="lookup-photos"
              take-label="Take a photo of the book"
              choose-label="Choose photos"
              multiple
              :disabled="busy || photos.lookup.length >= maxPhotos"
              :max-captures="maxPhotos - photos.lookup.length"
              camera-hint="Photograph the cover, the back or the copyright page. Press Done when you have them all."
              @change="choseLookupPhotos"
              @captured="(blob: Blob) => addLookupPhotos([blob])"
            />
            <template v-if="photos.lookup.length > 0">
              <span data-test="photo-count">{{ photos.lookup.length }} of {{ maxPhotos }} photos</span>
              <div
                v-for="(thumbnail, index) in lookupThumbnails"
                :key="thumbnail.url"
                class="add__thumbnail"
                data-test="photo-thumbnail"
              >
                <v-img
                  :src="thumbnail.url"
                  :alt="`Photo ${index + 1}`"
                  height="72"
                  width="54"
                />
                <v-btn
                  variant="text"
                  size="small"
                  :disabled="busy"
                  data-test="remove-photo"
                  @click="removePhoto(thumbnail.blob)"
                >
                  Remove
                </v-btn>
              </div>
              <v-btn
                variant="outlined"
                color="primary"
                :disabled="busy"
                data-test="read-photos"
                @click="lookUpPhotos"
              >
                Look up from photos
              </v-btn>
              <v-btn
                variant="text"
                :disabled="busy"
                data-test="clear-photos"
                @click="photos = { ...photos, lookup: [], kept: [] }"
              >
                Clear photos
              </v-btn>
            </template>
          </div>
          <KeepPhotosPicker
            v-if="thumbnails.length > 0 && !fillingPlaceholder"
            v-model="keptPhotos"
            :thumbnails="thumbnails"
            :disabled="busy"
          />
          <div
            v-if="photoFound && !form.isCollection"
            class="add__photos"
            data-test="photo-answers"
          >
            <v-text-field
              v-if="photoFound.asksYear"
              v-model="yearAnswer"
              label="Year printed"
              data-test="photo-year"
            />
            <v-select
              v-if="photoFound.asksFormat"
              v-model="formatAnswer"
              :items="formatItems"
              label="Format"
              clearable
              data-test="photo-format"
            />
            <v-btn
              variant="outlined"
              color="primary"
              :disabled="busy"
              data-test="none-of-these"
              @click="useReading(photoFound)"
            >
              None of these
            </v-btn>
            <v-btn
              variant="text"
              :disabled="busy"
              data-test="cancel-photo-match"
              @click="dismissPhotoMatch"
            >
              Cancel
            </v-btn>
          </div>
        </v-card>
        <v-card class="bc-section">
          <h2 class="bc-section-title">
            Book details
          </h2>
          <v-row dense>
            <v-col
              v-for="field in detailFields"
              :key="field.key"
              cols="12"
              :md="field.md"
            >
              <template v-if="field.key === 'authors'">
                <v-combobox
                  v-model="form.authors"
                  multiple
                  chips
                  closable-chips
                  :label="field.label"
                  :hint="field.hint"
                  persistent-hint
                  :class="{ add__proposed: isProposed('authors') }"
                  :error-messages="fieldErrors.authors"
                  data-test="authors"
                />
                <div
                  class="add__photos"
                  data-test="contributors"
                >
                  <v-chip
                    v-for="(contributor, index) in form.contributors"
                    :key="`${index}-${contributor.role}-${contributor.name}`"
                    closable
                    data-test="contributor"
                    @click:close="form.contributors.splice(index, 1)"
                  >
                    {{ contributor.name }} ({{ contributor.role }})
                  </v-chip>
                  <v-text-field
                    v-model="contributorName"
                    label="Other contributor"
                    hint="Editor, translator, illustrator and so on"
                    persistent-hint
                    density="compact"
                    data-test="contributor-name"
                    @keydown.enter.prevent="addContributor"
                  />
                  <v-select
                    v-model="contributorRole"
                    :items="contributorRoles"
                    label="Role"
                    density="compact"
                    data-test="contributor-role"
                  />
                  <v-btn
                    variant="outlined"
                    color="primary"
                    data-test="add-contributor"
                    @click="addContributor"
                  >
                    Add contributor
                  </v-btn>
                </div>
              </template>
              <v-combobox
                v-else-if="field.key === 'publisher'"
                v-model="form.publisher"
                :items="publisherOptions"
                :label="field.label"
                :hint="field.hint"
                persistent-hint
                :class="{ add__proposed: isProposed('publisher') }"
                :error-messages="fieldErrors.publisher"
                data-test="publisher"
              />
              <v-text-field
                v-else
                v-model="form[field.key]"
                :label="field.label"
                :hint="field.hint"
                :persistent-hint="field.hint !== undefined"
                :class="{ add__proposed: isProposed(field.key) }"
                :error-messages="fieldErrors[field.key]"
                :data-test="field.key"
              />
            </v-col>
            <v-col
              v-if="!form.isCollection"
              cols="12"
            >
              <v-textarea
                v-model="form.synopsis"
                label="Synopsis"
                hint="What the work is about. A lookup fills it in; edit it or leave it blank."
                persistent-hint
                counter="4000"
                maxlength="4000"
                :error-messages="fieldErrors.synopsis"
                data-test="synopsis"
              />
            </v-col>
            <v-col
              cols="12"
              md="6"
            >
              <v-select
                v-model="form.format"
                :items="formatItems"
                label="Format"
                :class="{ add__proposed: isProposed('format') }"
                :error-messages="fieldErrors.format"
                data-test="format"
              />
            </v-col>
            <v-col
              cols="12"
              md="6"
            >
              <v-select
                v-model="form.category"
                :class="{ add__proposed: isProposed('category') }"
                :items="categoryItems"
                label="Category"
                :error-messages="fieldErrors.category"
                data-test="category"
              />
            </v-col>
          </v-row>
        </v-card>
        <v-card class="bc-section">
          <h2 class="bc-section-title">
            Cover photo
          </h2>
          <div class="add__photos">
            <photo-source-buttons
              test-id="cover-photo"
              :take-label="photos.cover ? 'Take a new cover photo' : 'Take a cover photo'"
              :choose-label="photos.cover ? 'Choose a different image' : 'Choose a cover image'"
              :disabled="busy"
              camera-hint="Frame the cover and press Capture."
              @change="choseCover"
              @captured="cropCover"
            />
            <CoverCropDialog
              v-model="cropping"
              :source="coverToCrop"
              @cropped="croppedCover"
            />
            <v-btn
              v-if="photos.cover"
              variant="text"
              :disabled="busy"
              data-test="remove-cover"
              @click="photos = { ...photos, cover: null }"
            >
              Remove cover photo
            </v-btn>
          </div>
          <figure
            v-if="coverPreview"
            class="add__found-cover"
            data-test="cover-preview"
          >
            <img
              :src="coverPreview"
              alt="The cover photo that will be saved"
            >
            <figcaption>The cover photo that will be saved</figcaption>
          </figure>
          <div
            v-if="form.coverUrl"
            class="add__photos"
            data-test="found-cover"
          >
            <figure class="add__found-cover">
              <img
                :src="form.coverUrl"
                alt="Cover found by the lookup"
              >
              <figcaption>Cover preview</figcaption>
            </figure>
            <span>The lookup found this cover. A cover photo, if you add one, replaces it after saving.</span>
            <v-btn
              variant="text"
              :disabled="busy"
              data-test="remove-found-cover"
              @click="form.coverUrl = ''"
            >
              Remove found cover
            </v-btn>
          </div>
          <v-row dense>
            <v-col
              cols="12"
              md="6"
            >
              <v-text-field
                v-model="form.coverUrl"
                label="Default cover URL"
                hint="The book's cover on its own; an https image address"
                persistent-hint
                :error-messages="fieldErrors.coverUrl"
                data-test="default-cover-url"
              />
            </v-col>
            <v-col
              cols="12"
              md="6"
            >
              <v-text-field
                v-model="form.editionCoverUrl"
                label="Edition cover URL"
                hint="This edition's cover; leave it blank for none"
                persistent-hint
                :error-messages="fieldErrors.editionCoverUrl"
                data-test="edition-cover-url"
              />
            </v-col>
          </v-row>
        </v-card>
        <collection-rows
          v-if="form.isCollection"
          v-model="form"
          :genre-options="genreOptions"
          :genres-unavailable="genresUnavailable"
          :errors="rowErrors"
          :search="searchWorks"
        />
        <v-card
          v-else
          class="bc-section"
        >
          <h2 class="bc-section-title">
            Genres
          </h2>
          <genre-picker
            v-model="form.genreIds"
            :class="{ add__proposed: isProposed('genres') }"
            :options="genreOptions"
            :unavailable="genresUnavailable"
            :error="fieldErrors.genreIds"
          />
          <div
            v-if="subjectGenres.length > 0"
            data-test="lookup-subjects"
          >
            <p class="text-body-small">
              Lookup returned (fuzzy-matched against the preset list):
            </p>
            <v-chip
              v-for="subject in subjectGenres"
              :key="subject.subject"
              size="small"
              class="mr-1 mb-1"
              :disabled="subject.genreIds.length === 0"
              data-test="lookup-subject"
              @click="addGenres(subject.genreIds)"
            >
              {{ subject.subject }}
            </v-chip>
          </div>
        </v-card>
        <v-card
          class="bc-section"
          :class="{ add__proposed: isProposed('seriesName') || isProposed('seriesOrder') }"
        >
          <h2 class="bc-section-title">
            Series / collection
          </h2>
          <series-picker
            v-model:series-id="form.seriesId"
            v-model:series-name="form.seriesName"
            v-model:series-order="form.seriesOrder"
            :options="seriesOptions"
            :unavailable="seriesUnavailable"
            :error="fieldErrors.seriesName"
            :order-error="fieldErrors.seriesOrder"
          />
        </v-card>
        <v-card class="bc-section">
          <h2 class="bc-section-title">
            Copy
          </h2>
          <v-row dense>
            <v-col
              cols="12"
              md="4"
            >
              <v-select
                v-model="form.status"
                :items="statuses"
                label="Status"
                :error-messages="fieldErrors.status"
                data-test="status"
              />
            </v-col>
            <v-col
              cols="12"
              md="4"
            >
              <v-select
                v-model="form.rating"
                :items="ratings"
                label="Rating"
                :error-messages="fieldErrors.rating"
                data-test="rating"
              />
            </v-col>
            <v-col
              cols="12"
              md="4"
            >
              <v-select
                v-model="form.copyCondition"
                :items="conditionItems"
                label="Copy condition"
                :error-messages="fieldErrors.copyCondition"
                data-test="copyCondition"
              />
            </v-col>
            <v-col cols="12">
              <v-textarea
                v-model="form.notes"
                label="Notes"
                :class="{ add__proposed: isProposed('notes') }"
                :error-messages="fieldErrors.notes"
                data-test="notes"
              />
            </v-col>
          </v-row>
        </v-card>
        <RefusalNotice
          :items="refusals"
          lead="Not saved yet:"
          data-test="refusal"
          @go-to="focusField(formEl, $event)"
        />
        <div
          class="add__actions"
          data-test="actions"
        >
          <v-btn
            class="add__save"
            type="submit"
            color="primary"
            variant="flat"
            size="large"
            :loading="busy"
            data-test="save"
          >
            Save book
          </v-btn>
          <v-btn
            class="add__cancel"
            variant="outlined"
            size="large"
            :disabled="busy"
            data-test="cancel"
            @click="askCancel"
          >
            Cancel
          </v-btn>
          <v-checkbox
            v-model="addAnother"
            label="Add another?"
            density="compact"
            hide-details
            data-test="add-another"
          />
        </div>
      </form>

      <v-dialog
        v-model="confirmingCancel"
        max-width="420"
      >
        <v-card data-test="cancel-dialog">
          <DialogTitle @close="confirmingCancel = false">
            Discard this book?
          </DialogTitle>
          <v-card-text>The draft and any photos will be thrown away.</v-card-text>
          <v-card-actions>
            <v-btn
              variant="text"
              data-test="keep-draft"
              @click="confirmingCancel = false"
            >
              Keep editing
            </v-btn>
            <v-btn
              color="primary"
              variant="text"
              data-test="confirm-cancel"
              @click="cancel"
            >
              Discard
            </v-btn>
          </v-card-actions>
        </v-card>
      </v-dialog>

      <v-dialog
        v-model="helping"
        max-width="560"
      >
        <v-card data-test="help-dialog">
          <DialogTitle @close="helping = false">
            Adding a book
          </DialogTitle>
          <v-card-text>
            <p
              v-for="paragraph in helpParagraphs"
              :key="paragraph"
              class="add__help"
            >
              {{ paragraph }}
            </p>
          </v-card-text>
          <v-card-actions>
            <v-btn
              variant="text"
              data-test="close-help"
              @click="helping = false"
            >
              Close
            </v-btn>
          </v-card-actions>
        </v-card>
      </v-dialog>

      <add-book-assistant-sheet
        v-if="assistantShown"
        v-model="assistantOpen"
        :session="assistant"
        :photo-count="photos.lookup.length"
        @send="askAssistant"
        @retry="assistant.unsent !== null && askAssistant(assistant.unsent)"
        @use="useProposals"
        @dismiss="dismissProposal"
        @dismiss-all="dismissAllProposals"
        @use-cover="useProposedCover"
        @drop-cover="dropProposedCover"
        @use-crop="useProposedCrop"
        @drop-crop="dropProposedCrop"
        @adjust-crop="adjustProposedCrop"
        @open-set="openProposedSet"
        @drop-set="dropProposedSet"
        @restart="restartConversation"
        @change="choseLookupPhotos"
        @captured="(blob: Blob) => addLookupPhotos([blob])"
      />
      <CoverCropDialog
        v-model="adjusting"
        :source="adjustPhoto"
        :initial-box="adjustBox"
        :quarter-turns="adjustTurns"
        @cropped="useProposedCrop"
      />

      <isbn-scan-dialog
        v-if="scanning"
        @isbn="scanned"
        @close="scanning = false"
      />
    </v-container>
  </v-defaults-provider>
</template>

<style scoped>
.add {
  max-width: 960px;
  padding: var(--bc-space-20);
}

/* On a phone the title (with its help icon) takes a row and the actions wrap beneath it. */
.add__header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
}

.add__heading {
  display: flex;
  flex: 1 0 100%;
  align-items: center;
  gap: var(--bc-space-8);
}

.add__tools {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
  max-width: 100%;
}

/* Vuetify keeps a button's label on one line (on .v-btn__content); here a long label wraps instead. */
.add__tools :deep(.v-btn) {
  max-width: 100%;
  height: auto;
  min-height: 36px;
}

.add__tools :deep(.v-btn__content) {
  white-space: normal;
}

.add__help {
  margin-bottom: var(--bc-space-8);
}

/* Save book, Cancel and Add another? share one row; on a phone the two buttons span the width. */
.add__actions {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
}

.add__save,
.add__cancel {
  width: 100%;
}

.add__save {
  font-weight: 700;
}

.add__actions :deep(.v-checkbox) {
  flex: 0 0 auto;
}

@media (min-width: 768px) {
  .add__heading {
    flex: 0 1 auto;
  }

  .add__save,
  .add__cancel {
    width: auto;
  }

  .add__save {
    min-width: 200px;
  }
}

.add__photos {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-16);
}

.add__found-cover {
  margin: 0;
  text-align: center;
}

.add__found-cover img {
  display: block;
  max-width: 100%;
  max-height: 220px;
}

.add__thumbnail {
  display: flex;
  flex-direction: column;
  align-items: center;
}

/* A field the assistant filled in is tinted inside its own box until it is touched. */
.add__proposed :deep(.v-field) {
  background-color: color-mix(in srgb, var(--bc-color-brass) 18%, transparent);
}

.add__proposed-note {
  margin-bottom: var(--bc-space-16);
}

.add__alert {
  margin-bottom: var(--bc-space-16);
}

.add__reading {
  overflow-wrap: anywhere;
}
</style>
