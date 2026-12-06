<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import type { components } from '../api/schema';
import { conditions } from './addBookRules';
import { splitWords } from './bookDetailFormat';

type Problem = components['schemas']['HttpValidationProblemDetails'];
type BookCondition = components['schemas']['BookCondition'];

// Add or edit a copy, as the Blazor CopyFormDialog does: with no copyId it adds
// one to the edition. The server is the authority on every rule; the label
// limit here only keeps Save from a sure refusal (Copy.LabelMaxLength).
const props = defineProps<{ editionId: number; copyId?: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const labelMaxLength = 50;
const conditionItems = conditions.map((value) => ({ value, title: splitWords(value) }));

const isNew = computed(() => props.copyId === undefined);
const loading = ref(false);
// False when a copy to edit could not be loaded, so Save cannot overwrite it with blanks.
const ready = ref(false);
const saving = ref(false);
const error = ref('');
const condition = ref<BookCondition>('Good');
const dateAcquired = ref('');
const label = ref('');
const notes = ref('');

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const labelError = computed(() => (label.value.trim().length > labelMaxLength ? `At most ${labelMaxLength} characters.` : undefined));
const canSave = computed(() => ready.value && !loading.value && !saving.value && labelError.value === undefined);

function problemText(body: unknown, fallback: string): string {
  const problem = body as Problem | undefined;
  const first = problem?.errors ? Object.values(problem.errors)[0]?.[0] : undefined;
  return first ?? problem?.detail ?? fallback;
}

// A new copy was acquired today unless the user says otherwise, as in Blazor.
function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

function blankToNull(text: string): string | null {
  return text.trim() === '' ? null : text.trim();
}

async function load() {
  loading.value = true;
  ready.value = false;
  error.value = '';
  condition.value = 'Good';
  dateAcquired.value = '';
  label.value = '';
  notes.value = '';
  try {
    const copyId = props.copyId;
    if (copyId === undefined) {
      dateAcquired.value = today();
      ready.value = true;
      return;
    }
    const { data, response } = await api().GET('/api/copies/{copyId}/edit-form', { params: { path: { copyId } } });
    if (!data) {
      error.value = response.status === 404 ? 'Copy not found.' : `Could not load the copy. The server answered ${response.status}.`;
      return;
    }
    condition.value = data.condition;
    dateAcquired.value = data.dateAcquired ?? '';
    label.value = data.label ?? '';
    notes.value = data.notes ?? '';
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
  const fields = {
    condition: condition.value,
    dateAcquired: blankToNull(dateAcquired.value),
    notes: blankToNull(notes.value),
    label: blankToNull(label.value),
  };
  try {
    const copyId = props.copyId;
    const { error: body, response } = copyId === undefined
      ? await api().POST('/api/editions/{editionId}/copies', { params: { path: { editionId: props.editionId } }, body: fields })
      : await api().PUT('/api/copies/{copyId}', { params: { path: { copyId } }, body: fields });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      error.value = problemText(body, `Could not save the copy. The server answered ${response.status}.`);
    }
  } catch {
    error.value = 'Could not save the copy. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="480"
    scrollable
  >
    <v-card data-test="copy-dialog">
      <DialogTitle @close="open = false">
        {{ isNew ? 'Add copy' : 'Edit copy' }}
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
        <v-select
          v-model="condition"
          :items="conditionItems"
          label="Condition"
          data-test="copy-condition"
        />
        <v-text-field
          v-model="dateAcquired"
          type="date"
          label="Date acquired"
          clearable
          data-test="copy-date"
        />
        <v-text-field
          v-model="label"
          label="Label"
          hint="e.g. signed, reading copy, Dad's"
          persistent-hint
          :counter="labelMaxLength"
          :error-messages="labelError"
          class="mb-4"
          data-test="copy-label"
        />
        <v-textarea
          v-model="notes"
          label="Notes"
          rows="3"
          placeholder="e.g. signed, dust jacket, gift from..."
          data-test="copy-notes"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="copy-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="copy-save"
          @click="save"
        >
          Save
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
