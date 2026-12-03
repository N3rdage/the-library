<script setup lang="ts">
import { onMounted, reactive, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { clearDraft, loadDraft, saveDraft } from '../drafts/draftStore';
import {
  categories,
  conditions,
  emptyForm,
  formats,
  placeServerErrors,
  ratings,
  statuses,
  toRequest,
  validateForm,
  type AddBookForm,
  type FieldErrors,
} from './addBookRules';

type ExistingBookMatch = components['schemas']['ExistingBookMatch'];
type Problem = components['schemas']['HttpValidationProblemDetails'];
type TextField = 'title' | 'subtitle' | 'author' | 'isbn' | 'publisher' | 'datePrinted';

const props = defineProps<{ client?: Pick<ApiClient, 'GET' | 'POST'> }>();

const draftKey = 'add-book';
const noSignal = 'There is no signal, so nothing was saved. Your draft is kept; save again when you are back online.';
const textFields: { key: TextField; label: string; hint?: string }[] = [
  { key: 'title', label: 'Title' },
  { key: 'subtitle', label: 'Subtitle' },
  { key: 'author', label: 'Author' },
  { key: 'isbn', label: 'ISBN', hint: '10 or 13 digits, or leave it blank' },
  { key: 'publisher', label: 'Publisher' },
  { key: 'datePrinted', label: 'Date printed', hint: '1973, 1973-10 or 1973-10-12' },
];

const form = reactive<AddBookForm>(emptyForm());
const fieldErrors = ref<FieldErrors>({});
const generalErrors = ref<string[]>([]);
const notice = ref<{ kind: 'success' | 'info' | 'error'; text: string } | null>(null);
const restoredAt = ref<string | null>(null);
const existing = ref<ExistingBookMatch | null>(null);
const busy = ref(false);

const blankDraft = JSON.stringify(emptyForm());
let lastSeen = blankDraft;

function api() {
  return props.client ?? getApiClient();
}

watch(form, () => {
  const now = JSON.stringify(form);
  if (now === lastSeen) return;
  lastSeen = now;
  void (now === blankDraft ? clearDraft(draftKey) : saveDraft(draftKey, { ...form }));
});

onMounted(async () => {
  const draft = await loadDraft<AddBookForm>(draftKey);
  // Typing that beat the load stays; the watcher saves it as the draft.
  if (!draft || JSON.stringify(form) !== blankDraft) return;
  Object.assign(form, emptyForm(), draft.value);
  lastSeen = JSON.stringify(form);
  restoredAt.value = new Date(draft.savedAt).toLocaleString();
});

function clearMessages() {
  fieldErrors.value = {};
  generalErrors.value = [];
  notice.value = null;
  existing.value = null;
}

async function discard() {
  await clearDraft(draftKey);
  Object.assign(form, emptyForm());
  lastSeen = blankDraft;
  restoredAt.value = null;
  clearMessages();
}

async function finish(text: string) {
  await discard();
  notice.value = { kind: 'success', text };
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

async function save() {
  if (busy.value) return;
  clearMessages();
  const invalid = validateForm(form);
  if (Object.keys(invalid).length > 0) {
    fieldErrors.value = invalid;
    return;
  }
  busy.value = true;
  try {
    const request = toRequest(form);
    const { data, error, response } = await api().POST('/api/books', { body: request });
    if (data) {
      await finish(data.wishlistMessage ? `Saved. ${data.wishlistMessage}` : 'Saved.');
    } else if (response.status === 400) {
      const placed = placeServerErrors((error as Problem).errors);
      fieldErrors.value = placed.fields;
      generalErrors.value = placed.general;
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
      await finish(`Added another copy of ${match.title}.`);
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
  <v-container class="add">
    <h1 class="add__title">
      Add a book
    </h1>

    <v-alert
      v-if="restoredAt"
      type="info"
      variant="tonal"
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
      v-if="notice"
      :type="notice.kind"
      variant="tonal"
      class="add__alert"
      data-test="notice"
    >
      {{ notice.text }}
    </v-alert>

    <v-alert
      v-if="existing"
      type="warning"
      variant="tonal"
      class="add__alert"
      data-test="existing"
    >
      Already in the library: {{ existing.title }} by {{ existing.authors }}
      ({{ existing.copyCount }} {{ Number(existing.copyCount) === 1 ? 'copy' : 'copies' }}).
      <template #append>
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
      v-for="message in generalErrors"
      :key="message"
      type="error"
      variant="tonal"
      class="add__alert"
      data-test="general-error"
    >
      {{ message }}
    </v-alert>

    <form
      novalidate
      @submit.prevent="save"
    >
      <v-text-field
        v-for="field in textFields"
        :key="field.key"
        v-model="form[field.key]"
        :label="field.label"
        :hint="field.hint"
        :error-messages="fieldErrors[field.key]"
        :data-test="field.key"
      />
      <v-select
        v-model="form.format"
        :items="formats"
        label="Format"
        :error-messages="fieldErrors.format"
        data-test="format"
      />
      <v-select
        v-model="form.category"
        :items="categories"
        label="Category"
        :error-messages="fieldErrors.category"
        data-test="category"
      />
      <v-select
        v-model="form.status"
        :items="statuses"
        label="Status"
        :error-messages="fieldErrors.status"
        data-test="status"
      />
      <v-select
        v-model="form.rating"
        :items="ratings"
        label="Rating"
        :error-messages="fieldErrors.rating"
        data-test="rating"
      />
      <v-select
        v-model="form.copyCondition"
        :items="conditions"
        label="Copy condition"
        :error-messages="fieldErrors.copyCondition"
        data-test="copyCondition"
      />
      <v-textarea
        v-model="form.notes"
        label="Notes"
        :error-messages="fieldErrors.notes"
        data-test="notes"
      />
      <v-btn
        type="submit"
        color="primary"
        size="large"
        block
        :loading="busy"
        data-test="save"
      >
        Save
      </v-btn>
    </form>
  </v-container>
</template>

<style scoped>
.add {
  max-width: 600px;
  padding: var(--bc-space-20);
}

.add__title {
  color: var(--bc-color-leather);
  font-size: 1.75rem;
  font-weight: 700;
  margin-bottom: var(--bc-space-16);
}

.add__alert {
  margin-bottom: var(--bc-space-16);
}
</style>
