<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import RowAction from './RowAction.vue';
import { mdiClose } from '../theme/icons';
import SuggestField from './SuggestField.vue';
import type { components } from '../api/schema';
import { splitWords } from './bookDetailFormat';
import { problemText } from '../api/problemText';

// One copy a book can lend: its id and the words that tell it apart.
export interface LendableCopy {
  copyId: number;
  label: string;
}

// A copy with the book it belongs to, null when the dialog was not told.
interface FoundCopy extends LendableCopy {
  bookId: number | null;
}

// Lend copies to one borrower, as the Blazor LendDialog does. `copies` are the
// free copies of one book, offered in the "Add another copy" select. The
// server is the authority on every rule (already lent, removed, due before
// lent); the checks here only keep Lend from a sure refusal.
// With `searchable`, the dialog also finds any lendable book by title and adds
// its free copies, so several books go out in one loan (Loans page and Book
// detail).
// `bookId` and `bookTitle` name the book the `copies` belong to: once the loan
// holds copies of more than one book, those copies lead with the title as the
// searched ones do, and a searched copy of that book counts as the same book.
const props = defineProps<{
  copies: LendableCopy[];
  initialCopyId: number | null;
  searchable?: boolean;
  bookId?: number;
  bookTitle?: string;
  client?: ApiClient;
}>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ lent: [message: string] }>();

const suggestDelayMs = 250;
const minSearchLength = 2;

const borrower = ref('');
const lentOn = ref('');
const dueOn = ref('');
const chosenIds = ref<number[]>([]);
const addId = ref<number | null>(null);
// Copies found by the title search, kept so they stay named once chosen.
const found = ref<FoundCopy[]>([]);
const searchResults = ref<FoundCopy[]>([]);
// What the search box shows, held here so it can be emptied after a pick.
const searchBox = ref('');
// The trimmed text the results answer.
const searchText = ref('');
const searchPick = ref<number | null>(null);
const saving = ref(false);
const error = ref('');

let searchTimer: ReturnType<typeof setTimeout> | undefined;

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const known = computed<FoundCopy[]>(() => [
  ...props.copies.map((c) => ({ ...c, bookId: props.bookId ?? null })),
  ...found.value,
]);
const chosenCopies = computed(() => chosenIds.value
  .map((id) => known.value.find((c) => c.copyId === id))
  .filter((c): c is FoundCopy => c !== undefined));
const severalBooks = computed(() => new Set(chosenCopies.value.map((c) => c.bookId)).size > 1);
// The copies passed in carry no title; they name their book once it is not the only one.
const chosen = computed(() => chosenCopies.value.map((c) => ({
  copyId: c.copyId,
  label: severalBooks.value && props.bookTitle && props.copies.some((p) => p.copyId === c.copyId) ? `${props.bookTitle} — ${c.label}` : c.label,
})));
const unit = computed(() => (severalBooks.value ? 'books' : 'copies'));
const addable = computed(() => props.copies.filter((c) => !chosenIds.value.includes(c.copyId)));
const canLend = computed(() => chosen.value.length > 0 && lentOn.value !== '' && borrower.value.trim() !== '' && !saving.value);
const confirmLabel = computed(() => (saving.value ? 'Lending...' : chosen.value.length > 1 ? `Lend ${chosen.value.length} ${unit.value}` : 'Lend'));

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
  found.value = [];
  clearSearch();
  error.value = '';
}, { immediate: true });

async function suggestBorrowers(prefix: string): Promise<string[]> {
  const { data } = await api().GET('/api/loans/borrowers', { params: { query: { prefix } } });
  return data ?? [];
}

function clearSearch() {
  clearTimeout(searchTimer);
  searchResults.value = [];
  searchText.value = '';
  searchBox.value = '';
  searchPick.value = null;
}

// "Title — 1st ed. paperback (Very Good, signed)", as the Blazor search shows it.
// An unlabelled copy is tagged "Copy N", N being the number Book detail shows
// (its place among its edition's owned copies), when the book lists several
// copies or the copy is not the first, so copies of one edition read differently.
function copyLabel(book: components['schemas']['LendableBook'], copy: components['schemas']['LendableCopy']): string {
  const number = Number(copy.number);
  const tag = copy.label || (book.copies.length > 1 || number > 1 ? `Copy ${number}` : '');
  const detail = tag ? `${splitWords(copy.condition)}, ${tag}` : splitWords(copy.condition);
  return `${book.title} — ${copy.editionLabel} (${detail})`;
}

// Searched 250 ms after the last keystroke once there are two characters; an
// answer for text that has since changed is dropped, and copies already listed
// are left out.
function onSearchText(text: string | null) {
  if (searchResults.value.some((r) => r.label === text)) return;
  searchBox.value = text ?? '';
  const query = (text ?? '').trim();
  searchText.value = query;
  clearTimeout(searchTimer);
  if (query.length < minSearchLength) {
    searchResults.value = [];
    return;
  }
  searchTimer = setTimeout(async () => {
    try {
      const { data } = await api().GET('/api/loans/lendable', { params: { query: { query } } });
      if (searchText.value !== query) return;
      searchResults.value = (data ?? [])
        .flatMap((book) => book.copies.map((c) => ({ copyId: Number(c.copyId), label: copyLabel(book, c), bookId: Number(book.bookId) })))
        .filter((c) => !chosenIds.value.includes(c.copyId));
    } catch {
      if (searchText.value === query) searchResults.value = [];
    }
  }, suggestDelayMs);
}

function pickFound(id: number | null) {
  const copy = searchResults.value.find((c) => c.copyId === id);
  if (!copy) return;
  found.value = [...found.value.filter((c) => c.copyId !== id), copy];
  addCopy(id);
  clearSearch();
  // The autocomplete writes the picked title into its text after this update,
  // which would show it and search for it; both are undone once it has.
  void nextTick(clearSearch);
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
      emit('lent', count === 1 ? `Lent to ${name}` : `${count} ${unit.value} lent to ${name}`);
    } else {
      error.value = problemText(body) || `Could not lend the copies. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not lend the copies. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}

onBeforeUnmount(() => {
  clearTimeout(searchTimer);
});
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="480"
    scrollable
  >
    <v-card data-test="lend-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        Lend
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
        <SuggestField
          v-model="borrower"
          :fetch-suggestions="suggestBorrowers"
          label="Lent to"
          placeholder="Borrower's name"
          data-test="lend-borrower"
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
        <div class="text-title-small mb-1">
          {{ chosen.length }} {{ chosen.length === 1 ? 'copy' : unit }}
        </div>
        <div
          v-if="chosen.length === 0"
          class="text-body-medium mb-2"
        >
          {{ searchable ? 'Add at least one book to lend.' : 'Add at least one copy to lend.' }}
        </div>
        <div
          v-for="copy in chosen"
          :key="copy.copyId"
          class="d-flex align-center"
          data-test="lend-entry"
        >
          <span class="flex-grow-1 text-body-medium">{{ copy.label }}</span>
          <row-action
            :icon="mdiClose"
            :disabled="saving"
            :aria-label="`Remove ${copy.label}`"
            data-test="lend-entry-remove"
            @click="removeCopy(copy.copyId)"
          >
            Remove
          </row-action>
        </div>
        <v-autocomplete
          v-if="searchable"
          :model-value="searchPick"
          :search="searchBox"
          :items="searchResults"
          item-title="label"
          item-value="copyId"
          :label="chosen.length === 0 ? 'Find a book' : 'Add another book'"
          placeholder="Type a title..."
          no-filter
          hide-no-data
          :disabled="saving"
          class="mt-2"
          data-test="lend-search"
          @update:model-value="pickFound"
          @update:search="onSearchText"
        />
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
