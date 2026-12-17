<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import { categoryItems, conditionItems, formatItems } from './addBookRules';
import {
  addCount,
  confirmLabel,
  coverError,
  emptySetForm,
  hasSeries,
  previewSummary,
  rangeHint,
  setRoles,
  skippedText,
  toAddRequest,
  toPreviewRequest,
  totalError,
  type BookSetPreview,
} from './addSet';
import { typeItems } from './seriesEdit';
import type { SeriesPickerOption } from './pickerItems';
import RefusalNotice from './RefusalNotice.vue';
import { focusField, withServerRefusal, type FieldsRoot } from './refusal';
import SeriesPicker from './SeriesPicker.vue';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();
const router = useRouter();
const route = useRoute();

const previewDelayMs = 300;

const form = reactive(emptySetForm());
const seriesOptions = ref<SeriesPickerOption[]>([]);
const seriesUnavailable = ref(false);
const publisherOptions = ref<string[]>([]);
const orderUnused = ref('');
const contributorName = ref('');
const contributorRole = ref<'Author' | 'Editor'>('Author');
const preview = ref<BookSetPreview | null>(null);
const previewProblem = ref('');
const previewing = ref(false);
const saving = ref(false);
const error = ref('');

const isExisting = computed(() => form.seriesId !== null);
const count = computed(() => addCount(preview.value));
const coverProblem = computed(() => coverError(form.coverUrl));
const totalProblem = computed(() => totalError(form));
const canAdd = computed(
  () =>
    !saving.value &&
    !previewing.value &&
    count.value > 0 &&
    hasSeries(form) &&
    form.contributors.length > 0 &&
    !coverProblem.value &&
    !totalProblem.value,
);

const formEl = ref<FieldsRoot>(null);
// Why Add is off, or what the server refused, beside the button.
const refusals = computed(() => {
  const series = hasSeries(form);
  let rangeMessage = '';
  if (series && count.value === 0 && !previewing.value && !previewProblem.value) {
    rangeMessage = form.range.trim() === '' ? 'Enter the volumes you own, such as 1-22.' : 'Those volumes add no new books.';
  }
  return withServerRefusal(
    [
      { label: 'Series', message: series ? '' : 'Pick a series, or type a name for a new one.', target: 'series' },
      { label: 'Total volumes', message: totalProblem.value ?? '', target: 'total' },
      { label: 'Author or editor', message: form.contributors.length > 0 ? '' : 'Add at least one author or editor.', target: 'contributor-name' },
      { label: 'Cover web address', message: coverProblem.value ?? '', target: 'cover-url' },
      { label: 'Volumes you own', message: rangeMessage, target: 'range' },
    ],
    error.value,
    null,
  );
});

// A query value only when it is one string; an array or nothing is ignored.
function queryText(value: unknown): string {
  return typeof value === 'string' ? value.trim() : '';
}

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function loadOptions() {
  try {
    const { data } = await api().GET('/api/series/options');
    if (data) seriesOptions.value = data;
    else seriesUnavailable.value = true;
  } catch {
    seriesUnavailable.value = true;
  }
  const wanted = Number(route.query.seriesId);
  const match = seriesOptions.value.find((option) => Number(option.id) === wanted);
  if (match) {
    form.seriesId = Number(match.id);
    form.seriesName = match.name;
  } else {
    // From the Add book assistant: an existing series by name, else a new one.
    const name = queryText(route.query.seriesName);
    if (name) {
      const named = seriesOptions.value.find((option) => option.name.trim().toLowerCase() === name.toLowerCase());
      if (named) {
        form.seriesId = Number(named.id);
        form.seriesName = named.name;
      } else {
        form.seriesName = name;
      }
    }
  }
  const range = queryText(route.query.range);
  if (range) form.range = range;
  try {
    const { data } = await api().GET('/api/publishers/options');
    if (data) publisherOptions.value = data.map((option) => option.name);
  } catch {
    // Without the list the Publisher field still takes free text.
  }
}

onMounted(loadOptions);

function addContributor() {
  const name = contributorName.value.trim();
  if (!name) return;
  form.contributors.push({ name, role: contributorRole.value });
  contributorName.value = '';
}

// The preview follows the series and range as they change; an answer for an
// earlier request is dropped so a slow reply cannot overwrite a newer one.
let timer: ReturnType<typeof setTimeout> | undefined;
let latest = 0;

function schedulePreview() {
  clearTimeout(timer);
  const request = toPreviewRequest(form);
  const ticket = ++latest;
  preview.value = null;
  previewProblem.value = '';
  if (!request) {
    previewing.value = false;
    return;
  }
  previewing.value = true;
  timer = setTimeout(async () => {
    try {
      const { data, error: problem, response } = await api().POST('/api/book-sets/preview', { body: request });
      if (ticket !== latest) return;
      if (data) preview.value = data;
      else previewProblem.value = problemText(problem) || `Could not check the set. The server answered ${response.status}.`;
    } catch {
      if (ticket === latest) previewProblem.value = 'Could not check the set. Check your connection and try again.';
    } finally {
      if (ticket === latest) previewing.value = false;
    }
  }, previewDelayMs);
}

watch(() => [form.seriesId, form.seriesName, form.range], schedulePreview);
onBeforeUnmount(() => clearTimeout(timer));

async function add() {
  if (!canAdd.value) return;
  saving.value = true;
  error.value = '';
  try {
    const { data, error: problem, response } = await api().POST('/api/book-sets', { body: toAddRequest(form) });
    if (data) {
      await router.push(`/series/${data.seriesId}`);
    } else {
      error.value = problemText(problem) || `Could not add the set. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not add the set. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-container class="add-set">
    <h1 class="bc-page-title">
      Add a set
    </h1>
    <p class="mb-4">
      Add a numbered set of books you own in one go, such as volumes 1 to 22 of an encyclopedia.
    </p>

    <v-form
      ref="formEl"
      data-test="form"
      @submit.prevent="add"
    >
      <series-picker
        v-model:series-order="orderUnused"
        :series-id="form.seriesId"
        :series-name="form.seriesName"
        :options="seriesOptions"
        :unavailable="seriesUnavailable"
        unavailable-hint="The series list could not be loaded, so a set cannot be added. Reload the page to try again."
        hide-order
        @update:series-id="form.seriesId = $event"
        @update:series-name="form.seriesName = $event"
      />
      <template v-if="!isExisting">
        <v-select
          v-model="form.seriesType"
          :items="typeItems"
          label="Type"
          data-test="type"
        />
        <v-text-field
          v-model="form.expectedCount"
          label="Total volumes in the set (optional)"
          hint="Leave blank to use the highest volume you own."
          persistent-hint
          inputmode="numeric"
          :error-messages="totalProblem"
          data-test="total"
        />
      </template>

      <div
        class="my-4"
        data-test="contributors"
      >
        <v-chip
          v-for="(contributor, index) in form.contributors"
          :key="`${index}-${contributor.role}-${contributor.name}`"
          closable
          data-test="contributor"
          @click:close="form.contributors.splice(index, 1)"
        >
          {{ contributor.name }} ({{ contributor.role }})
        </v-chip>
        <v-text-field
          v-model="contributorName"
          label="Author or editor"
          hint="At least one is needed. Press Enter or Add contributor."
          persistent-hint
          data-test="contributor-name"
          @keydown.enter.prevent="addContributor"
        />
        <v-select
          v-model="contributorRole"
          :items="setRoles"
          label="Role"
          data-test="contributor-role"
        />
        <v-btn
          variant="outlined"
          color="primary"
          data-test="add-contributor"
          @click="addContributor"
        >
          Add contributor
        </v-btn>
      </div>

      <v-combobox
        v-model="form.publisher"
        :items="publisherOptions"
        label="Publisher"
        hint="Pick an existing publisher, or type a new one"
        persistent-hint
        data-test="publisher"
      />
      <v-select
        v-model="form.format"
        :items="formatItems"
        label="Format"
        data-test="format"
      />
      <v-select
        v-model="form.condition"
        :items="conditionItems"
        label="Condition"
        data-test="condition"
      />
      <v-select
        v-model="form.category"
        :items="categoryItems"
        label="Category"
        data-test="category"
      />
      <v-text-field
        v-model="form.coverUrl"
        label="Cover web address (optional)"
        hint="One cover shared by every book in the set."
        persistent-hint
        :error-messages="coverProblem"
        data-test="cover-url"
      />

      <v-text-field
        v-model="form.range"
        label="Volumes you own"
        :hint="rangeHint"
        persistent-hint
        class="mt-4"
        data-test="range"
      />

      <div
        class="my-4"
        aria-live="polite"
        data-test="preview"
      >
        <v-alert
          v-if="previewProblem"
          type="error"
          data-test="preview-problem"
        >
          {{ previewProblem }}
        </v-alert>
        <template v-else-if="preview">
          <p data-test="preview-summary">
            {{ previewSummary(preview) }}
          </p>
          <p
            v-if="preview.firstTitle"
            data-test="preview-titles"
          >
            From “{{ preview.firstTitle }}” to “{{ preview.lastTitle }}”.
          </p>
          <p
            v-if="preview.existingVolumes.length > 0"
            data-test="preview-skipped"
          >
            {{ skippedText(preview) }}
          </p>
        </template>
      </div>

      <RefusalNotice
        :items="refusals"
        data-test="error"
        @go-to="focusField(formEl, $event)"
      />
      <v-btn
        type="submit"
        color="primary"
        :disabled="!canAdd"
        :loading="saving"
        data-test="confirm"
      >
        {{ confirmLabel(count) }}
      </v-btn>
    </v-form>
  </v-container>
</template>
