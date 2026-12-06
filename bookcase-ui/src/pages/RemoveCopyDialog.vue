<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import type { components } from '../api/schema';

type Problem = components['schemas']['HttpValidationProblemDetails'];
type CopyDisposition = components['schemas']['CopyDisposition'];

// Take a copy out of the collection, as the Blazor RemoveCopyDialog does. The
// server is the authority on every rule (a lent copy, one already removed); the
// note limit here only keeps Remove from a sure refusal (Copy.RemovalNoteMaxLength).
const props = defineProps<{ copyId: number; copyLabel: string; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ removed: [copyId: number, reason: CopyDisposition] }>();

const noteMaxLength = 500;
const reasons: CopyDisposition[] = ['Donated', 'Lost', 'Damaged', 'Sold'];

const reason = ref<CopyDisposition | null>(null);
const removedOn = ref('');
const note = ref('');
const saving = ref(false);
const error = ref('');

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const noteError = computed(() => (note.value.trim().length > noteMaxLength ? `At most ${noteMaxLength} characters.` : undefined));
const canRemove = computed(() => reason.value !== null && removedOn.value !== '' && noteError.value === undefined && !saving.value);

function problemText(body: unknown, fallback: string): string {
  const problem = body as Problem | undefined;
  const first = problem?.errors ? Object.values(problem.errors)[0]?.[0] : undefined;
  return first ?? problem?.detail ?? fallback;
}

// A copy left today unless the user says otherwise, as in Blazor.
function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  reason.value = null;
  removedOn.value = today();
  note.value = '';
  error.value = '';
}, { immediate: true });

async function remove() {
  const chosen = reason.value;
  if (chosen === null || !canRemove.value) return;
  saving.value = true;
  error.value = '';
  try {
    const { error: body, response } = await api().POST('/api/copies/{copyId}/removal', {
      params: { path: { copyId: props.copyId } },
      body: { reason: chosen, removedOn: removedOn.value, note: note.value.trim() === '' ? null : note.value.trim() },
    });
    if (response.ok) {
      open.value = false;
      emit('removed', props.copyId, chosen);
    } else {
      error.value = problemText(body, `Could not remove the copy. The server answered ${response.status}.`);
    }
  } catch {
    error.value = 'Could not remove the copy. Check your connection and try again.';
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
    <v-card data-test="remove-dialog">
      <DialogTitle @close="open = false">
        Remove {{ copyLabel }}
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
          v-model="reason"
          :items="reasons"
          label="Reason"
          data-test="remove-reason"
        />
        <v-text-field
          v-model="removedOn"
          type="date"
          label="Removed on"
          data-test="remove-date"
        />
        <v-textarea
          v-model="note"
          label="Note"
          rows="2"
          :counter="noteMaxLength"
          :error-messages="noteError"
          data-test="remove-note"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="remove-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canRemove"
          :loading="saving"
          data-test="remove-confirm"
          @click="remove"
        >
          {{ saving ? 'Removing...' : 'Remove' }}
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
