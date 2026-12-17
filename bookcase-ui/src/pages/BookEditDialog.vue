<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import RefusalNotice from './RefusalNotice.vue';
import { focusField, serverRefusal, showRefusal, withServerRefusal, type FieldsRoot, type Refusal } from './refusal';
import type { components } from '../api/schema';

type SeriesOption = components['schemas']['SeriesPickerOption'];
type Category = components['schemas']['BookCategory'];

// Edit book details: what the Blazor BookEditDialog edits. The server is the
// authority on every rule; the checks here only keep Save from a sure refusal.
const props = defineProps<{ bookId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const NONE = 0;
const categories: { title: string; value: Category }[] = [
  { title: 'Fiction', value: 'Fiction' },
  { title: 'Non-Fiction', value: 'NonFiction' },
];

const loading = ref(false);
// True once the book has loaded; until then no field is blamed for anything.
const ready = ref(false);
const saving = ref(false);
const error = ref('');
const title = ref('');
const category = ref<Category>('Fiction');
const coverUrl = ref('');
const loadedCoverUrl = ref('');
const seriesId = ref<number>(NONE);
const seriesOrder = ref('');
const synopsis = ref('');
const seriesOptions = ref<SeriesOption[]>([]);

const seriesItems = computed(() => [
  { title: 'None', value: NONE },
  ...seriesOptions.value.map((s) => ({ title: `${s.name} (${s.type})`, value: Number(s.id) })),
]);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

// The cover URL as loaded stays saveable while unchanged; an edited one has to
// be an https address.
const coverError = computed(() => {
  const url = coverUrl.value.trim();
  if (url === loadedCoverUrl.value.trim() || url === '') return '';
  return /^https:\/\/\S+$/i.test(url) ? '' : 'Enter an https:// address, or leave it blank.';
});

const canSave = computed(() => !loading.value && !saving.value && title.value.trim() !== '' && coverError.value === '');

const fieldsEl = ref<FieldsRoot>(null);
const refusedAt = ref<Refusal | null>(null);
const serverFields = {
  title: { label: 'Title', target: 'edit-title' },
  coverurl: { label: 'Cover image URL', target: 'edit-cover' },
  seriesorder: { label: 'Order / position', target: 'edit-order' },
  synopsis: { label: 'Synopsis', target: 'edit-synopsis' },
};
// Why Save is off, or what the server refused, beside the button.
const refusals = computed(() =>
  withServerRefusal(
    ready.value
      ? [
          { label: 'Title', message: title.value.trim() === '' ? 'Title is required.' : '', target: 'edit-title' },
          { label: 'Cover image URL', message: coverError.value, target: 'edit-cover' },
        ]
      : [],
    error.value,
    refusedAt.value,
  ),
);

// Switching series resets the order (it belonged to the previous series);
// picking the same one again leaves it.
function onSeriesChange(value: number | null) {
  const next = value ?? NONE;
  if (next === seriesId.value) return;
  seriesId.value = next;
  seriesOrder.value = '';
}

async function load() {
  loading.value = true;
  ready.value = false;
  error.value = '';
  try {
    const [form, series] = await Promise.all([
      api().GET('/api/books/{bookId}/edit-form', { params: { path: { bookId: props.bookId } } }),
      api().GET('/api/series/options'),
    ]);
    if (!form.data) {
      error.value = form.response.status === 404 ? 'That book no longer exists.' : `Could not load the book. The server answered ${form.response.status}.`;
      return;
    }
    title.value = form.data.title;
    category.value = form.data.category;
    coverUrl.value = form.data.coverUrl ?? '';
    loadedCoverUrl.value = coverUrl.value;
    seriesId.value = form.data.seriesId == null ? NONE : Number(form.data.seriesId);
    seriesOrder.value = form.data.seriesOrder ?? '';
    synopsis.value = form.data.synopsis ?? '';
    seriesOptions.value = series.data ?? [];
    ready.value = true;
  } catch {
    error.value = 'Could not reach the server. Check your connection and try again.';
  } finally {
    loading.value = false;
  }
}

watch(open, (isOpen) => {
  if (isOpen) void load();
}, { immediate: true });

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  refusedAt.value = null;
  try {
    const { error: body, response } = await api().PUT('/api/books/{bookId}', {
      params: { path: { bookId: props.bookId } },
      body: {
        title: title.value,
        category: category.value,
        coverUrl: coverUrl.value,
        seriesId: seriesId.value === NONE ? null : seriesId.value,
        seriesOrder: seriesId.value === NONE ? null : seriesOrder.value,
        synopsis: synopsis.value,
      },
    });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      refusedAt.value = serverRefusal(body, `Could not save the details. The server answered ${response.status}.`, serverFields);
      error.value = refusedAt.value.message;
    }
  } catch {
    error.value = 'Could not save the details. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
  await showRefusal(fieldsEl.value, refusals.value);
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="600"
    scrollable
  >
    <v-card data-test="edit-dialog">
      <DialogTitle @close="open = false">
        Edit book details
      </DialogTitle>
      <v-card-text ref="fieldsEl">
        <v-text-field
          v-model="title"
          label="Title"
          :error-messages="title.trim() === '' ? 'Title is required.' : undefined"
          data-test="edit-title"
        />
        <v-select
          v-model="category"
          :items="categories"
          label="Category"
          data-test="edit-category"
        />
        <v-text-field
          v-model="coverUrl"
          label="Cover image URL"
          hint="Optional. Shown on the Library list and the Book detail header."
          persistent-hint
          :error-messages="coverError"
          data-test="edit-cover"
        />
        <v-select
          :model-value="seriesId"
          :items="seriesItems"
          label="Series / Collection"
          data-test="edit-series"
          @update:model-value="onSeriesChange"
        />
        <v-text-field
          v-if="seriesId !== NONE"
          v-model="seriesOrder"
          label="Order / position"
          hint="Whole number, or '4.5' for an interquel."
          persistent-hint
          data-test="edit-order"
        />
        <v-textarea
          v-model="synopsis"
          label="Synopsis"
          hint="The book as a whole, such as a collection's blurb. Leave blank for none."
          persistent-hint
          counter="4000"
          maxlength="4000"
          rows="4"
          data-test="edit-synopsis"
        />
      </v-card-text>
      <RefusalNotice
        class="px-6"
        :items="refusals"
        data-test="dialog-error"
        @go-to="focusField(fieldsEl, $event)"
      />
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="edit-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="edit-save"
          @click="save"
        >
          Save
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
