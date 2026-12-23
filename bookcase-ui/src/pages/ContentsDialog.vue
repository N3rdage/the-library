<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import ContentsPhotosSection from './ContentsPhotosSection.vue';
import type { BatchRow } from './contentsPhotos';
import { mdiClose } from '../theme/icons';
import { problemText } from '../api/problemText';

// Contents: a table of contents for a compendium. Typed or pasted text is read
// by the server into lines (its parser owns the rules) and saved as new works;
// a line whose title is already on the book is marked and skipped. From photos
// reads a photographed contents page instead, and its ticked lines are saved
// through the batch attach in one request.
const props = defineProps<{
  bookId: number;
  workTitles: string[];
  suggestedAuthor: string;
  client?: ApiClient;
}>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [result: { added: number; skipped: number }] }>();

interface Row { key: number; title: string; author: string }

const mode = ref<'text' | 'photos'>('text');
const photoPlan = ref<{ rows: BatchRow[]; blocked: boolean }>({ rows: [], blocked: false });
const defaultAuthor = ref('');
const pasted = ref('');
const rows = ref<Row[]>([]);
const saving = ref(false);
const reading = ref(false);
const error = ref('');
let nextKey = 0;

function api(): ApiClient {
  return props.client ?? getApiClient();
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  mode.value = 'text';
  defaultAuthor.value = props.suggestedAuthor;
  pasted.value = '';
  rows.value = [];
  error.value = '';
}, { immediate: true });

watch(mode, () => { error.value = ''; });

const known = computed(() => new Set(props.workTitles.map((t) => t.trim().toLowerCase())));

function onBook(row: Row): boolean {
  const title = row.title.trim().toLowerCase();
  return title !== '' && known.value.has(title);
}

const newCount = computed(() => mode.value === 'photos'
  ? photoPlan.value.rows.length
  : rows.value.filter((r) => r.title.trim() !== '' && !onBook(r)).length);
const canSave = computed(() => newCount.value > 0 && !(mode.value === 'photos' && photoPlan.value.blocked));
const saveLabel = computed(() => `Save ${newCount.value} ${newCount.value === 1 ? 'work' : 'works'}`);
const authorPlaceholder = computed(() => defaultAuthor.value.trim() || 'Author');

async function readLines() {
  if (reading.value) return;
  reading.value = true;
  error.value = '';
  try {
    const { data, error: body, response } = await api().POST('/api/books/contents/parse', {
      body: { text: pasted.value },
    });
    if (!response.ok || !data) {
      error.value = problemText(body) || `Could not read the lines. The server answered ${response.status}.`;
      return;
    }
    rows.value = data.lines.map((l) => ({ key: nextKey++, title: l.title, author: l.author ?? '' }));
  } catch {
    error.value = 'Could not read the lines. Check your connection and try again.';
  } finally {
    reading.value = false;
  }
}

function removeRow(row: Row) {
  rows.value = rows.value.filter((r) => r !== row);
}

async function saveText() {
  const { data, error: body, response } = await api().POST('/api/books/{bookId}/works/contents', {
    params: { path: { bookId: props.bookId } },
    body: {
      defaultAuthor: defaultAuthor.value.trim() || null,
      lines: rows.value
        .filter((r) => r.title.trim() !== '')
        .map((r) => ({ title: r.title.trim(), author: r.author.trim() || null })),
    },
  });
  if (!response.ok || !data) {
    error.value = problemText(body) || `Could not save the contents. The server answered ${response.status}.`;
  } else {
    open.value = false;
    emit('saved', { added: Number(data.added), skipped: Number(data.skipped) });
  }
}

async function savePhotos() {
  const { data, error: body, response } = await api().POST('/api/books/{bookId}/works/batch', {
    params: { path: { bookId: props.bookId } },
    body: { rows: photoPlan.value.rows, singleAuthor: false, singleGenre: false, sharedAuthors: null, sharedGenreIds: null },
  });
  if (!response.ok || !data) {
    error.value = problemText(body) || `Could not save the contents. The server answered ${response.status}.`;
  } else {
    open.value = false;
    emit('saved', { added: Number(data.added), skipped: 0 });
  }
}

async function save() {
  if (saving.value || !canSave.value) return;
  saving.value = true;
  error.value = '';
  try {
    await (mode.value === 'photos' ? savePhotos() : saveText());
  } catch {
    error.value = 'Could not save the contents. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="800"
    scrollable
  >
    <v-card data-test="contents-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        Contents
      </DialogTitle>
      <v-card-text>
        <v-btn-toggle
          v-model="mode"
          mandatory
          density="compact"
          variant="outlined"
          class="mb-4"
        >
          <v-btn
            value="text"
            data-test="contents-mode-text"
          >
            Paste or type
          </v-btn>
          <v-btn
            value="photos"
            data-test="contents-mode-photos"
          >
            From photos
          </v-btn>
        </v-btn-toggle>
        <template v-if="mode === 'text'">
          <p class="text-body-medium text-medium-emphasis mb-4">
            Paste or type the contents, one work per line. Add <b>/ Author</b>
            to a line when its author differs from the default. List numbers
            and page numbers are dropped.
          </p>
          <v-text-field
            v-model="defaultAuthor"
            label="Default author"
            variant="outlined"
            density="compact"
            data-test="contents-default-author"
          />
          <v-textarea
            v-model="pasted"
            label="Contents"
            variant="outlined"
            rows="8"
            data-test="contents-text"
          />
          <v-btn
            size="small"
            variant="outlined"
            color="primary"
            class="mb-4"
            :loading="reading"
            data-test="contents-read"
            @click="readLines"
          >
            Read lines
          </v-btn>
        </template>
        <ContentsPhotosSection
          v-else
          :book-id="bookId"
          :client="api()"
          @plan="photoPlan = $event"
        />
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="dialog-error"
        >
          {{ error }}
        </v-alert>
        <template v-if="mode === 'text'">
          <div
            v-for="row in rows"
            :key="row.key"
            class="d-flex align-center flex-wrap ga-2"
            data-test="contents-row"
          >
            <v-text-field
              v-model="row.title"
              label="Title"
              variant="outlined"
              density="compact"
              hide-details
              style="flex: 2 1 12rem"
              data-test="contents-title"
            />
            <v-text-field
              v-model="row.author"
              label="Author"
              :placeholder="authorPlaceholder"
              variant="outlined"
              density="compact"
              hide-details
              style="flex: 1 1 9rem"
              data-test="contents-author"
            />
            <v-btn
              :icon="mdiClose"
              size="small"
              variant="text"
              aria-label="Remove line"
              data-test="contents-remove"
              @click="removeRow(row)"
            />
            <v-chip
              v-if="onBook(row)"
              size="small"
              data-test="contents-on-book"
            >
              already on this book
            </v-chip>
          </div>
        </template>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="contents-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="saving || !canSave"
          :loading="saving"
          data-test="contents-save"
          @click="save"
        >
          {{ saveLabel }}
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
