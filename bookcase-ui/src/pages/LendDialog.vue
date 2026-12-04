<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';

type Problem = components['schemas']['HttpValidationProblemDetails'];

// One copy a book can lend: its id and the words that tell it apart.
export interface LendableCopy {
  copyId: number;
  label: string;
}

// Lend copies of this book to one borrower, as the Blazor LendDialog does for
// the copies of one book. The server is the authority on every rule (already
// lent, removed, due before lent); the checks here only keep Lend from a sure
// refusal.
const props = defineProps<{ copies: LendableCopy[]; initialCopyId: number | null; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ lent: [message: string] }>();

const suggestDelayMs = 250;

const borrower = ref('');
const lentOn = ref('');
const dueOn = ref('');
const chosenIds = ref<number[]>([]);
const addId = ref<number | null>(null);
const suggestions = ref<string[]>([]);
const saving = ref(false);
const error = ref('');

let suggestTimer: ReturnType<typeof setTimeout> | undefined;

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const chosen = computed(() => chosenIds.value
  .map((id) => props.copies.find((c) => c.copyId === id))
  .filter((c): c is LendableCopy => c !== undefined));
const addable = computed(() => props.copies.filter((c) => !chosenIds.value.includes(c.copyId)));
const canLend = computed(() => chosen.value.length > 0 && lentOn.value !== '' && borrower.value.trim() !== '' && !saving.value);
const confirmLabel = computed(() => (saving.value ? 'Lending...' : chosen.value.length > 1 ? `Lend ${chosen.value.length} copies` : 'Lend'));

function problemText(body: unknown, fallback: string): string {
  const problem = body as Problem | undefined;
  const first = problem?.errors ? Object.values(problem.errors)[0]?.[0] : undefined;
  return first ?? problem?.detail ?? fallback;
}

// Lent today unless the user says otherwise, as in Blazor.
function today(): string {
  const now = new Date();
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  borrower.value = '';
  lentOn.value = today();
  dueOn.value = '';
  chosenIds.value = props.initialCopyId === null ? [] : [props.initialCopyId];
  addId.value = null;
  suggestions.value = [];
  error.value = '';
}, { immediate: true });

// Typed text is the name; suggestions for it are asked 250 ms after the last
// keystroke, and an answer for text that has since changed is dropped.
function onBorrowerText(text: string | null) {
  borrower.value = text ?? '';
  clearTimeout(suggestTimer);
  const prefix = borrower.value.trim();
  suggestTimer = setTimeout(async () => {
    try {
      const { data } = await api().GET('/api/loans/borrowers', { params: { query: { prefix } } });
      if (borrower.value.trim() === prefix) suggestions.value = data ?? [];
    } catch {
      suggestions.value = [];
    }
  }, suggestDelayMs);
}

function addCopy(id: number | null) {
  if (id === null || chosenIds.value.includes(id)) return;
  chosenIds.value = [...chosenIds.value, id];
  addId.value = null;
  error.value = '';
}

function removeCopy(id: number) {
  chosenIds.value = chosenIds.value.filter((c) => c !== id);
}

async function lend() {
  if (!canLend.value) return;
  const name = borrower.value.trim();
  const count = chosen.value.length;
  saving.value = true;
  error.value = '';
  try {
    const { error: body, response } = await api().POST('/api/loans', {
      body: {
        copyIds: chosen.value.map((c) => c.copyId),
        borrowerName: name,
        lentOn: lentOn.value,
        dueOn: dueOn.value === '' ? null : dueOn.value,
      },
    });
    if (response.ok) {
      open.value = false;
      emit('lent', count === 1 ? `Lent to ${name}` : `${count} copies lent to ${name}`);
    } else {
      error.value = problemText(body, `Could not lend the copies. The server answered ${response.status}.`);
    }
  } catch {
    error.value = 'Could not lend the copies. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}

onBeforeUnmount(() => clearTimeout(suggestTimer));
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="480"
    scrollable
  >
    <v-card data-test="lend-dialog">
      <v-card-title>Lend</v-card-title>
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
        <v-combobox
          :model-value="borrower"
          :items="suggestions"
          label="Lent to"
          placeholder="Borrower's name"
          hide-no-data
          data-test="lend-borrower"
          @update:model-value="onBorrowerText"
          @update:search="onBorrowerText"
        />
        <v-text-field
          v-model="lentOn"
          type="date"
          label="Lent on"
          data-test="lend-date"
        />
        <v-text-field
          v-model="dueOn"
          type="date"
          label="Due back (optional)"
          clearable
          data-test="lend-due"
        />
        <div class="text-subtitle-2 mb-1">
          {{ chosen.length }} {{ chosen.length === 1 ? 'copy' : 'copies' }}
        </div>
        <div
          v-if="chosen.length === 0"
          class="text-body-2 mb-2"
        >
          Add at least one copy to lend.
        </div>
        <div
          v-for="copy in chosen"
          :key="copy.copyId"
          class="d-flex align-center"
          data-test="lend-entry"
        >
          <span class="flex-grow-1 text-body-2">{{ copy.label }}</span>
          <v-btn
            size="x-small"
            variant="text"
            :disabled="saving"
            :aria-label="`Remove ${copy.label}`"
            data-test="lend-entry-remove"
            @click="removeCopy(copy.copyId)"
          >
            Remove
          </v-btn>
        </div>
        <v-select
          v-if="addable.length"
          :model-value="addId"
          :items="addable"
          item-title="label"
          item-value="copyId"
          label="Add another copy"
          :disabled="saving"
          class="mt-2"
          data-test="lend-add"
          @update:model-value="addCopy"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="lend-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canLend"
          :loading="saving"
          data-test="lend-confirm"
          @click="lend"
        >
          {{ confirmLabel }}
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
