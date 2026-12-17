<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import RefusalNotice from './RefusalNotice.vue';
import { focusField, serverRefusal, showRefusal, withServerRefusal, type FieldsRoot, type Refusal } from './refusal';
import type { components } from '../api/schema';
import { conditions, formats, normaliseIsbn } from './addBookRules';
import { formFromLookup } from './lookupMapping';
import { splitWords } from './bookDetailFormat';
import { resizeToJpeg } from '../photos/resizeJpeg';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import CoverCropDialog from '../photos/CoverCropDialog.vue';
import { uploadEditionCoverAfterSave } from './photoLookup';

type BookFormat = components['schemas']['BookFormat'];
type BookCondition = components['schemas']['BookCondition'];

// Add or edit an edition, as the Blazor EditionFormDialog does: with no
// editionId it adds one to the book, with its first copy. The server is the
// authority on every rule; the cover check here only keeps Save from a sure refusal.
const props = defineProps<{ bookId: number; editionId?: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
// `saved` carries a warning when the edition was saved but its cover photo was not.
const emit = defineEmits<{ saved: [warning?: string] }>();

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
// An optional cover photo, cropped and redrawn as a JPEG, uploaded once the edition is saved.
const photo = ref<Blob | null>(null);
// The resized photo being cropped; the photo kept before stays until a crop is used.
const cropping = ref(false);
const toCrop = ref<Blob | null>(null);

async function chosePhoto(event: Event) {
  const field = event.target as HTMLInputElement;
  const file = field.files?.[0];
  field.value = '';
  if (!file) return;
  try {
    cropPhoto(await resizeToJpeg(file));
  } catch {
    error.value = 'That photo could not be prepared. Try another one.';
  }
}

function cropPhoto(ready: Blob) {
  toCrop.value = ready;
  cropping.value = true;
  error.value = '';
}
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

const fieldsEl = ref<FieldsRoot>(null);
const refusedAt = ref<Refusal | null>(null);
const serverFields = {
  isbn: { label: 'ISBN', target: 'edition-isbn' },
  format: { label: 'Format', target: 'edition-format' },
  publisher: { label: 'Publisher', target: 'edition-publisher' },
  dateprinted: { label: 'Date printed', target: 'edition-date' },
  coverurl: { label: 'Cover image URL', target: 'edition-cover' },
};
// Why Save is off, or what the server refused, beside the button.
const refusals = computed(() =>
  withServerRefusal(
    ready.value ? [{ label: 'Cover image URL', message: coverError.value ?? '', target: 'edition-cover' }] : [],
    error.value,
    refusedAt.value,
  ),
);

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
  photo.value = null;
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
  refusedAt.value = null;
  const fields = {
    isbn: isbn.value.trim() === '' ? null : isbn.value.trim(),
    format: format.value,
    publisher: publisher.value.trim() === '' ? null : publisher.value.trim(),
    datePrinted: datePrinted.value,
    coverUrl: coverUrl.value,
  };
  try {
    const editionId = props.editionId;
    const { data, error: body, response } = editionId === undefined
      ? await api().POST('/api/books/{bookId}/editions', {
        params: { path: { bookId: props.bookId } },
        body: { ...fields, firstCopyCondition: firstCopyCondition.value },
      })
      : await api().PUT('/api/editions/{editionId}', { params: { path: { editionId } }, body: fields });
    if (response.ok) {
      // The save writes the cover URL field, so the photo goes up after it to win.
      const warning = await uploadEditionCoverAfterSave(api(), editionId ?? Number(data?.editionId), photo.value);
      open.value = false;
      emit('saved', warning ?? undefined);
    } else {
      refusedAt.value = serverRefusal(body, `Could not save the edition. The server answered ${response.status}.`, serverFields);
      error.value = refusedAt.value.message;
    }
  } catch {
    error.value = 'Could not save the edition. Check your connection and try again.';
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
    <v-card data-test="edition-dialog">
      <DialogTitle @close="open = false">
        {{ isNew ? 'Add edition' : 'Edit edition' }}
      </DialogTitle>
      <v-card-text ref="fieldsEl">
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
          class="text-body-small mb-4"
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
        <div class="d-flex flex-wrap align-center ga-2 mb-4">
          <photo-source-buttons
            test-id="edition-photo-file"
            :take-label="photo ? 'Take a new cover photo' : 'Take a cover photo'"
            :choose-label="photo ? 'Choose a different image' : 'Choose a cover image'"
            :disabled="saving"
            camera-hint="Frame the cover and press Capture."
            @change="chosePhoto"
            @captured="cropPhoto"
          />
          <v-btn
            v-if="photo"
            variant="text"
            :disabled="saving"
            data-test="edition-photo-remove"
            @click="photo = null"
          >
            Remove cover photo
          </v-btn>
          <span
            v-if="photo"
            class="text-body-small"
            data-test="edition-photo-note"
          >
            A photo is chosen and is uploaded when you save; it replaces the address above.
          </span>
        </div>
        <v-select
          v-if="isNew"
          v-model="firstCopyCondition"
          :items="conditionItems"
          label="Condition of first copy"
          data-test="edition-condition"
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
      <CoverCropDialog
        v-model="cropping"
        :source="toCrop"
        @cropped="photo = $event"
      />
    </v-card>
  </v-dialog>
</template>
