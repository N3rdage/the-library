<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import CollectionRows from './CollectionRows.vue';
import { collectionRequest, emptyForm, emptyRow, type WorkSearchResult } from './addBookRules';
import type { GenrePickerOption } from './pickerItems';
import { problemText } from '../api/problemText';

// Add multiple works: rows of new or existing works attached to this book in
// one save. The server is the authority on every rule; the count only keeps
// Save from a sure refusal.
const props = defineProps<{ bookId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [added: number] }>();

const form = ref(emptyForm());
const genreOptions = ref<GenrePickerOption[]>([]);
const genresUnavailable = ref(false);
const saving = ref(false);
const error = ref('');
const info = ref('');

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const workCount = computed(() => form.value.rows
  .filter((row) => row.attachedWorkId !== null || row.title.trim() !== '').length);

const saveLabel = computed(() => `Save ${workCount.value} ${workCount.value === 1 ? 'work' : 'works'}`);

async function loadGenres() {
  try {
    const { data } = await api().GET('/api/genres/options');
    genreOptions.value = data ?? [];
    genresUnavailable.value = !data;
  } catch {
    genreOptions.value = [];
    genresUnavailable.value = true;
  }
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  form.value = emptyForm();
  error.value = '';
  info.value = '';
  void loadGenres();
}, { immediate: true });

// Works already on this book are left out by the server.
async function search(query: string): Promise<WorkSearchResult[]> {
  try {
    const { data } = await api().GET('/api/works/search', {
      params: { query: { q: query, bookId: props.bookId } },
    });
    return data ?? [];
  } catch {
    return [];
  }
}

// Picking an existing work on the last row opens a fresh row below it.
watch(() => form.value.rows[form.value.rows.length - 1]?.attachedWorkId, (attached) => {
  if (attached !== null && attached !== undefined) form.value.rows.push(emptyRow());
});

async function save() {
  if (saving.value || workCount.value === 0) return;
  saving.value = true;
  error.value = '';
  info.value = '';
  try {
    const { data, error: body, response } = await api().POST('/api/books/{bookId}/works/batch', {
      params: { path: { bookId: props.bookId } },
      body: collectionRequest(form.value),
    });
    if (!response.ok) {
      error.value = problemText(body) || `Could not save the works. The server answered ${response.status}.`;
    } else if (!data || Number(data.added) === 0) {
      info.value = 'Nothing to add — every row was either empty or already attached to this book.';
    } else {
      open.value = false;
      emit('saved', Number(data.added));
    }
  } catch {
    error.value = 'Could not save the works. Check your connection and try again.';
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
    <v-card data-test="add-multiple-works-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        Add multiple works
      </DialogTitle>
      <v-card-text>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="dialog-error"
        >
          {{ error }}
        </v-alert>
        <v-alert
          v-if="info"
          type="info"
          density="compact"
          class="mb-4"
          data-test="dialog-info"
        >
          {{ info }}
        </v-alert>
        <collection-rows
          v-model="form"
          heading="Works to add"
          :genre-options="genreOptions"
          :genres-unavailable="genresUnavailable"
          :errors="{}"
          :search="search"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="add-multiple-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="saving || workCount === 0"
          :loading="saving"
          data-test="add-multiple-save"
          @click="save"
        >
          {{ saveLabel }}
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
