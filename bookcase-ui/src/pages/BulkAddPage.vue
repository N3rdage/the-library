<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';
import { useDisplay } from 'vuetify';
import { getApiClient, type ApiClient } from '../api/client';
import { startScan, type StopScan } from '../scan/barcodeScanner';
import { normaliseIsbn } from './addBookRules';
import type { components } from '../api/schema';
import { providerItems } from './aiProviders';
import BulkAddActions from './BulkAddActions.vue';
import BulkAddPhotoCapture from './BulkAddPhotoCapture.vue';
import BulkAddSeriesSuggestion from './BulkAddSeriesSuggestion.vue';
import DialogTitle from './DialogTitle.vue';
import HelpButton from './HelpButton.vue';
import StatusChip from './StatusChip.vue';
import { formPageDefaults } from '../theme/vuetify';
import {
  acceptAll,
  acceptSeries,
  applyLookup,
  applyMiss,
  canAcceptAll,
  hasIsbn,
  newRow,
  readIsbnPhoto,
  saveRow,
  statusChip,
  undoSeries,
  type BulkRow,
} from './bulkAdd';

const props = defineProps<{ client?: Pick<ApiClient, 'GET' | 'POST'> }>();

const helpParagraphs = [
  'Add a pile of books by ISBN: type or paste each one into Add ISBN and press Enter, or use Scan barcode. Each ISBN becomes a row in the grid once it has been looked up.',
  'On a found row, press Accept to save it as a book, or Follow-up to save it with the follow-up tag so you can check it by hand later. Accept all saves every found row that is not already in your library.',
];

const { mdAndUp } = useDisplay();
const rows = ref<BulkRow[]>([]);
const isbnInput = ref('');
const genreNames = ref(new Map<number, string>());
const helping = ref(false);
const scanning = ref(false);
const scanError = ref<string | null>(null);
const scanHost = ref<HTMLElement | null>(null);
const accepting = ref(false);
const providers = ref<components['schemas']['AIProvider'][]>([]);
const provider = ref<components['schemas']['AIProvider'] | null>(null);
const askAiForGenres = ref(false);
const photoActive = ref(false);
const photoReading = ref(false);
const photoError = ref<string | null>(null);
let nextId = 0;
let stopScan: StopScan | null = null;

const canAccept = computed(() => canAcceptAll(rows.value));

function api() {
  return props.client ?? getApiClient();
}

// Genre names are only for display; without them the chips are left out and the save still sends the ids.
onMounted(async () => {
  try {
    const { data } = await api().GET('/api/genres/options');
    if (data) genreNames.value = new Map(data.map((genre) => [Number(genre.id), genre.name]));
  } catch {
    genreNames.value = new Map();
  }
});

// Without providers the picker and the AI switch are left out or disabled; lookups still work.
onMounted(async () => {
  try {
    const { data } = await api().GET('/api/ai/providers');
    if (data) {
      providers.value = data.providers;
      provider.value = data.defaultProvider ?? data.providers[0] ?? null;
    }
  } catch {
    providers.value = [];
  }
});

async function lookUp(row: BulkRow) {
  try {
    const query = { ...(provider.value ? { provider: provider.value } : {}), ...(askAiForGenres.value ? { askAiForGenres: true } : {}) };
    const { data } = await api().GET('/api/lookups/isbn/{isbn}', { params: { path: { isbn: row.isbn }, query } });
    if (data) applyLookup(row, data);
    else applyMiss(row);
  } catch {
    applyMiss(row);
  }
}

// Typing the same ISBN twice adds a second row (a second copy); the scanner skips one already in the grid.
function addIsbn(isbn: string) {
  const bare = normaliseIsbn(isbn.trim());
  if (bare === '') return;
  rows.value.unshift(newRow(nextId++, bare));
  void lookUp(rows.value[0]!);
}

function addTyped() {
  addIsbn(isbnInput.value);
  isbnInput.value = '';
}

function scanned(isbn: string) {
  if (!hasIsbn(rows.value, isbn)) addIsbn(isbn);
}

async function stopScanner() {
  scanning.value = false;
  const stop = stopScan;
  stopScan = null;
  await stop?.();
}

async function toggleScanner() {
  if (scanning.value) {
    await stopScanner();
    return;
  }
  scanError.value = null;
  photoActive.value = false;
  scanning.value = true;
  await nextTick();
  try {
    const stop = await startScan(scanHost.value!, scanned);
    if (scanning.value) stopScan = stop;
    else await stop();
  } catch {
    scanning.value = false;
    scanError.value = 'The camera could not be opened. Check that this site may use it, or type the ISBN instead.';
  }
}

onBeforeUnmount(() => void stopScanner());

// Scanner and photo capture share the camera, so opening one closes the other.
async function togglePhoto() {
  photoError.value = null;
  if (!photoActive.value) await stopScanner();
  photoActive.value = !photoActive.value;
}

// The camera stays live for the next book; Cancel photo closes it.
async function photographed(photo: Blob) {
  photoReading.value = true;
  photoError.value = null;
  const read = await readIsbnPhoto(api(), photo, provider.value);
  photoReading.value = false;
  if ('failure' in read) photoError.value = read.failure;
  else scanned(read.isbn);
}

function accepted(row: BulkRow) {
  void acceptSeries(api(), row);
}

function remove(row: BulkRow) {
  rows.value = rows.value.filter((other) => other.id !== row.id);
}

// A row leaves the grid only once its save succeeded.
async function accept(row: BulkRow, followUp = false): Promise<boolean> {
  const saved = await saveRow(api(), row, followUp);
  if (saved) remove(row);
  return saved;
}

// A failed row can be far down the grid, so after Accept all the first one is
// scrolled into view and the actions say how many are left unsaved.
const grid = ref<{ $el: HTMLElement } | null>(null);
const acceptedAll = ref(false);
const failedCount = computed(() => rows.value.filter((row) => row.error).length);

function showFirstFailure() {
  grid.value?.$el.querySelector<HTMLElement>('[data-test="row-error"]')?.scrollIntoView?.({ block: 'center' });
}

async function acceptEverything() {
  accepting.value = true;
  try {
    await acceptAll(rows.value, (row) => accept(row));
  } finally {
    accepting.value = false;
  }
  acceptedAll.value = true;
  await nextTick();
  showFirstFailure();
}

function genresOf(row: BulkRow): { name: string; ai: boolean }[] {
  return row.genreIds.flatMap((id) => {
    const name = genreNames.value.get(id);
    return name === undefined ? [] : [{ name, ai: row.aiGenreIds.includes(id) }];
  });
}
</script>

<template>
  <v-defaults-provider :defaults="formPageDefaults">
    <v-container class="bulk">
      <div class="bulk__header">
        <h1 class="bc-page-title">
          Bulk add books
        </h1>
        <HelpButton
          title="Help: bulk add"
          @click="helping = true"
        />
      </div>

      <v-card class="bc-section">
        <div
          class="bulk__camera"
          data-test="camera-actions"
        >
          <v-btn
            variant="flat"
            :color="scanning ? 'error' : 'primary'"
            class="bulk__camera-button"
            data-test="scan"
            @click="toggleScanner"
          >
            {{ scanning ? 'Stop scanner' : 'Scan barcode' }}
          </v-btn>
          <v-btn
            :variant="photoActive ? 'flat' : 'outlined'"
            :color="photoActive ? 'error' : 'primary'"
            class="bulk__camera-button"
            data-test="photo"
            @click="togglePhoto"
          >
            {{ photoActive ? 'Cancel photo' : 'Photo ISBN' }}
          </v-btn>
        </div>
        <div class="bulk__input">
          <v-text-field
            v-model="isbnInput"
            label="Add ISBN"
            placeholder="9780345391803"
            inputmode="numeric"
            autocomplete="off"
            hide-details
            data-test="isbn"
            @keyup.enter="addTyped"
          />
          <v-btn
            variant="outlined"
            color="primary"
            :disabled="isbnInput.trim() === ''"
            data-test="add"
            @click="addTyped"
          >
            Add
          </v-btn>
        </div>
        <p class="bulk__hint">
          Type or paste an ISBN and press Enter, or scan a barcode with your camera.
        </p>
        <v-select
          v-if="providers.length > 0"
          v-model="provider"
          :items="providerItems(providers)"
          label="AI provider"
          density="compact"
          hide-details
          data-test="provider"
        />
        <span
          v-else
          class="text-body-medium text-medium-emphasis"
          data-test="no-provider"
        >
          No AI provider configured
        </span>
        <v-switch
          v-model="askAiForGenres"
          label="Ask AI for genres"
          :disabled="providers.length === 0"
          hide-details
          data-test="ask-ai"
        />
        <v-alert
          v-if="photoError"
          type="warning"
          density="compact"
          data-test="photo-error"
        >
          {{ photoError }}
        </v-alert>
        <bulk-add-photo-capture
          v-if="photoActive"
          :reading="photoReading"
          @photo="photographed"
          @failed="photoError = $event"
        />
        <v-alert
          v-if="scanError"
          type="warning"
          density="compact"
          data-test="scan-error"
        >
          {{ scanError }}
        </v-alert>
        <div v-if="scanning">
          <div
            id="bulk-scan-host"
            ref="scanHost"
            class="bc-camera"
          />
          <p class="bulk__hint">
            Point your camera at the ISBN barcode on the back of the book.
          </p>
        </div>
      </v-card>

      <v-card
        v-if="rows.length > 0"
        ref="grid"
        class="bc-section"
      >
        <div class="bulk__header">
          <h2 class="bc-section-title">
            Discovered ({{ rows.length }})
          </h2>
          <v-btn
            v-if="canAccept"
            color="success"
            variant="flat"
            size="small"
            :loading="accepting"
            data-test="accept-all"
            @click="acceptEverything"
          >
            Accept all
          </v-btn>
          <p
            v-if="acceptedAll && failedCount > 0"
            class="text-error"
            role="alert"
            data-test="accept-failed"
          >
            {{ failedCount === 1 ? '1 row was not saved.' : `${failedCount} rows were not saved.` }}
            <v-btn
              variant="text"
              size="small"
              data-test="go-to-failed"
              @click="showFirstFailure"
            >
              Go to {{ failedCount === 1 ? 'it' : 'the first' }}
            </v-btn>
          </p>
        </div>

        <v-table v-if="mdAndUp">
          <thead>
            <tr>
              <th />
              <th>ISBN</th>
              <th>Title</th>
              <th>Author</th>
              <th>Source</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in rows"
              :key="row.id"
              data-test="row"
            >
              <td>
                <v-img
                  v-if="row.coverUrl"
                  :src="row.coverUrl"
                  alt=""
                  width="40"
                  height="56"
                  cover
                />
                <span v-else>--</span>
              </td>
              <td>{{ row.isbn }}</td>
              <td>
                <v-text-field
                  v-if="row.status === 'notFound'"
                  v-model="row.title"
                  placeholder="Book title..."
                  density="compact"
                  hide-details
                  data-test="title-input"
                />
                <span
                  v-else
                  data-test="title"
                >{{ row.title }}</span>
                <div v-if="genresOf(row).length > 0">
                  <v-chip
                    v-for="genre in genresOf(row)"
                    :key="genre.name"
                    size="x-small"
                    data-test="genre"
                  >
                    {{ genre.name }}<sup
                      v-if="genre.ai"
                      class="text-info"
                      title="Suggested by AI"
                      data-test="ai-genre"
                    >AI</sup>
                  </v-chip>
                </div>
                <bulk-add-series-suggestion
                  :row="row"
                  @accept="accepted(row)"
                  @undo="undoSeries(row)"
                />
              </td>
              <td>
                <v-text-field
                  v-model="row.author"
                  placeholder="Author(s) - use commas for co-authors"
                  density="compact"
                  hide-details
                  data-test="author-input"
                />
              </td>
              <td>
                <v-progress-circular
                  v-if="row.status === 'searching'"
                  indeterminate
                  size="20"
                />
                <span
                  v-else
                  data-test="source"
                >{{ row.source }}</span>
              </td>
              <td>
                <status-chip
                  :color="statusChip(row).color"
                  data-test="status"
                >
                  {{ statusChip(row).label }}
                </status-chip>
              </td>
              <td>
                <bulk-add-actions
                  :row="row"
                  @accept="accept(row)"
                  @follow-up="accept(row, true)"
                  @skip="row.action = 'skipped'"
                  @remove="remove(row)"
                />
              </td>
            </tr>
          </tbody>
        </v-table>

        <div v-else>
          <v-card
            v-for="row in rows"
            :key="row.id"
            variant="outlined"
            class="bulk__card"
            data-test="row"
          >
            <div class="bulk__card-body">
              <v-img
                v-if="row.coverUrl"
                :src="row.coverUrl"
                alt=""
                width="40"
                height="56"
                cover
                class="bulk__cover"
              />
              <div class="bulk__card-fields">
                <v-text-field
                  v-if="row.status === 'notFound'"
                  v-model="row.title"
                  placeholder="Book title..."
                  density="compact"
                  hide-details
                  data-test="title-input"
                />
                <strong
                  v-else
                  data-test="title"
                >{{ row.title }}</strong>
                <v-text-field
                  v-model="row.author"
                  placeholder="Author(s) - commas for co-authors"
                  density="compact"
                  hide-details
                  data-test="author-input"
                />
                <small>{{ row.isbn }}</small>
                <div v-if="genresOf(row).length > 0">
                  <v-chip
                    v-for="genre in genresOf(row)"
                    :key="genre.name"
                    size="x-small"
                    data-test="genre"
                  >
                    {{ genre.name }}<sup
                      v-if="genre.ai"
                      class="text-info"
                      title="Suggested by AI"
                      data-test="ai-genre"
                    >AI</sup>
                  </v-chip>
                </div>
                <bulk-add-series-suggestion
                  :row="row"
                  @accept="accepted(row)"
                  @undo="undoSeries(row)"
                />
                <div>
                  <status-chip
                    :color="statusChip(row).color"
                    data-test="status"
                  >
                    {{ statusChip(row).label }}
                  </status-chip>
                  <span
                    v-if="row.source"
                    data-test="source"
                  > {{ row.source }}</span>
                </div>
                <bulk-add-actions
                  :row="row"
                  @accept="accept(row)"
                  @follow-up="accept(row, true)"
                  @skip="row.action = 'skipped'"
                  @remove="remove(row)"
                />
              </div>
            </div>
          </v-card>
        </div>
      </v-card>

      <v-btn
        variant="outlined"
        :to="{ name: 'home' }"
        data-test="back-home"
      >
        Back to home
      </v-btn>

      <v-dialog
        v-model="helping"
        max-width="560"
      >
        <v-card data-test="help-dialog">
          <DialogTitle @close="helping = false">
            Bulk add
          </DialogTitle>
          <v-card-text>
            <p
              v-for="paragraph in helpParagraphs"
              :key="paragraph"
              class="bulk__help"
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
    </v-container>
  </v-defaults-provider>
</template>

<style scoped>
.bulk {
  max-width: 1100px;
  padding: var(--bc-space-20);
}

.bulk__header {
  display: flex;
  align-items: center;
  gap: var(--bc-space-8);
}

.bulk__input {
  display: flex;
  align-items: center;
  gap: var(--bc-space-8);
}

.bulk__camera {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-16);
}

/* On a phone the camera is the main way in: Scan is a full-width filled button, Photo sits under it. */
@media (max-width: 599px) {
  .bulk__camera {
    flex-direction: column;
    gap: var(--bc-space-12);
  }

  .bulk__camera-button {
    width: 100%;
  }
}

.bulk__hint,
.bulk__help {
  margin-bottom: var(--bc-space-8);
}

.bulk__card {
  margin-bottom: var(--bc-space-8);
  padding: var(--bc-space-8);
}

.bulk__card-body {
  display: flex;
  gap: var(--bc-space-8);
}

.bulk__cover {
  flex: 0 0 40px;
}

.bulk__card-fields {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--bc-space-8);
  min-width: 0;
}
</style>
