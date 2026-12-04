<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { conditions, formats, normaliseIsbn } from './addBookRules';
import { formFromLookup } from './lookupMapping';
import { splitWords } from './bookDetailFormat';

type Problem = components['schemas']['HttpValidationProblemDetails'];
type BookFormat = components['schemas']['BookFormat'];
type BookCondition = components['schemas']['BookCondition'];

// Add or edit an edition, as the Blazor EditionFormDialog does: with no
// editionId it adds one to the book, with its first copy. The server is the
// authority on every rule; the cover check here only keeps Save from a sure refusal.
const props = defineProps<{ bookId: number; editionId?: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const coverMessage = 'Use an https:// address with a host name (no IP address, user name or port).';
const formatItems = formats.map((value) => ({ value, title: splitWords(value) }));
const conditionItems = conditions.map((value) => ({ value, title: splitWords(value) }));

const isNew = computed(() => props.editionId === undefined);
const loading = ref(false);
// False when an edition to edit could not be loaded, so Save cannot overwrite it with blanks.
const ready = ref(false);
const saving = ref(false);
const looking = ref(false);
const error = ref('');
const lookupMessage = ref('');
const isbn = ref('');
const format = ref<BookFormat>('TradePaperback');
const publisher = ref('');
const datePrinted = ref('');
const coverUrl = ref('');
const firstCopyCondition = ref<BookCondition>('Good');
const publisherOptions = ref<string[]>([]);
// The cover URL as loaded: a stored URL stays saveable while unchanged.
const loadedCoverUrl = ref('');

function api(): ApiClient {
  return props.client ?? getApiClient();
}

function acceptableCover(url: string): boolean {
  const trimmed = url.trim();
  if (trimmed === '' || trimmed === loadedCoverUrl.value.trim()) return true;
  try {
    const parsed = new URL(trimmed);
    const isIp = /^[\d.]+$/.test(parsed.hostname) || parsed.hostname.includes(':');
    const isLocal = parsed.hostname === 'localhost' || parsed.hostname.endsWith('.localhost');
    return parsed.protocol === 'https:' && !isIp && !isLocal && parsed.username === '' && parsed.password === '' && parsed.port === '';
  } catch {
    return false;
  }
}

const coverError = computed(() => (acceptableCover(coverUrl.value) ? undefined : coverMessage));
const canSave = computed(() => ready.value && !loading.value && !saving.value && coverError.value === undefined);

function problemText(body: unknown, fallback: string): string {
  const problem = body as Problem | undefined;
  const first = problem?.errors ? Object.values(problem.errors)[0]?.[0] : undefined;
  return first ?? problem?.detail ?? fallback;
}

async function load() {
  loading.value = true;
  ready.value = false;
  error.value = '';
  lookupMessage.value = '';
  isbn.value = '';
  format.value = 'TradePaperback';
  publisher.value = '';
  datePrinted.value = '';
  coverUrl.value = '';
  loadedCoverUrl.value = '';
  firstCopyCondition.value = 'Good';
  try {
    const editionId = props.editionId;
    const [form, publishers] = await Promise.all([
      editionId === undefined
        ? undefined
        : api().GET('/api/editions/{editionId}/edit-form', { params: { path: { editionId } } }),
      api().GET('/api/publishers/options').catch(() => undefined),
    ]);
    publisherOptions.value = publishers?.data?.map((option) => option.name) ?? [];
    if (!form) {
      ready.value = true;
      return;
    }
    if (!form.data) {
      error.value = form.response.status === 404 ? 'Edition not found.' : `Could not load the edition. The server answered ${form.response.status}.`;
      return;
    }
    isbn.value = form.data.isbn ?? '';
    format.value = form.data.format;
    publisher.value = form.data.publisher ?? '';
    datePrinted.value = form.data.datePrinted;
    coverUrl.value = form.data.coverUrl ?? '';
    loadedCoverUrl.value = coverUrl.value;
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

// Fills what is still blank and never overwrites what was typed; the format
// follows the lookup whenever it has one.
async function lookUp() {
  lookupMessage.value = '';
  const typed = isbn.value.trim();
  if (typed === '') {
    lookupMessage.value = 'Enter an ISBN to look up.';
    return;
  }
  looking.value = true;
  try {
    const { data, response } = await api().GET('/api/lookups/isbn/{isbn}', {
      params: { path: { isbn: normaliseIsbn(typed) } },
    });
    if (!data?.match) {
      lookupMessage.value = response.status < 400 || response.status === 404
        ? `No match found for ISBN ${typed}.`
        : `Could not look up ISBN ${typed}. The server answered ${response.status}.`;
      return;
    }
    const found = formFromLookup(data.match);
    if (publisher.value.trim() === '' && found.publisher) publisher.value = found.publisher;
    if (coverUrl.value.trim() === '' && found.coverUrl) coverUrl.value = found.coverUrl;
    if (datePrinted.value.trim() === '' && found.datePrinted) datePrinted.value = found.datePrinted;
    if (found.format) format.value = found.format;
    lookupMessage.value = `Prefilled from ${data.match.source}. Edit anything before saving.`;
  } catch {
    lookupMessage.value = 'Could not reach the server. Check your connection and try again.';
  } finally {
    looking.value = false;
  }
}

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  const fields = {
    isbn: isbn.value.trim() === '' ? null : isbn.value.trim(),
    format: format.value,
    publisher: publisher.value.trim() === '' ? null : publisher.value.trim(),
    datePrinted: datePrinted.value,
    coverUrl: coverUrl.value,
  };
  try {
    const editionId = props.editionId;
    const { error: body, response } = editionId === undefined
      ? await api().POST('/api/books/{bookId}/editions', {
        params: { path: { bookId: props.bookId } },
        body: { ...fields, firstCopyCondition: firstCopyCondition.value },
      })
      : await api().PUT('/api/editions/{editionId}', { params: { path: { editionId } }, body: fields });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      error.value = problemText(body, `Could not save the edition. The server answered ${response.status}.`);
    }
  } catch {
    error.value = 'Could not save the edition. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="600"
    scrollable
  >
    <v-card data-test="edition-dialog">
      <v-card-title>{{ isNew ? 'Add edition' : 'Edit edition' }}</v-card-title>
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
        <div class="d-flex ga-2 align-start">
          <v-text-field
            v-model="isbn"
            label="ISBN"
            :hint="isNew ? undefined : 'Leave blank for pre-1974 / self-published editions.'"
            :persistent-hint="!isNew"
            data-test="edition-isbn"
          />
          <v-btn
            v-if="isNew"
            variant="outlined"
            class="mt-2"
            :disabled="looking || isbn.trim() === ''"
            :loading="looking"
            data-test="edition-lookup"
            @click="lookUp"
          >
            Look up
          </v-btn>
        </div>
        <p
          v-if="lookupMessage"
          class="text-caption mb-4"
          data-test="lookup-message"
        >
          {{ lookupMessage }}
        </p>
        <v-select
          v-model="format"
          :items="formatItems"
          label="Format"
          data-test="edition-format"
        />
        <v-combobox
          v-model="publisher"
          :items="publisherOptions"
          label="Publisher"
          hint="Pick an existing publisher, or type a new one."
          persistent-hint
          class="mb-4"
          data-test="edition-publisher"
        />
        <v-text-field
          v-model="datePrinted"
          label="Date printed"
          hint="Year, 'Month Year', or full date (e.g. 1987, Oct 1987, 1987-10-12)."
          persistent-hint
          class="mb-4"
          data-test="edition-date"
        />
        <v-text-field
          v-model="coverUrl"
          label="Cover image URL"
          :error-messages="coverError"
          data-test="edition-cover"
        />
        <v-select
          v-if="isNew"
          v-model="firstCopyCondition"
          :items="conditionItems"
          label="Condition of first copy"
          data-test="edition-condition"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="edition-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="edition-save"
          @click="save"
        >
          Save
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
