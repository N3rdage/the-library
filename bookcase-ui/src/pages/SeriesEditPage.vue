<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useRouter } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import DialogTitle from './DialogTitle.vue';
import HelpButton from './HelpButton.vue';
import SeriesBooksCard from './SeriesBooksCard.vue';
import { toSeriesBook, type SeriesBook } from './seriesBooks';
import {
  authorError,
  authorMaxLength,
  descriptionError,
  descriptionMaxLength,
  expectedCountError,
  nameError,
  nameMaxLength,
  showsExpectedCount,
  toRequest,
  typeItems,
  type SeriesForm,
} from './seriesEdit';

// `id` is the route's :id and is absent on /series/new; `client` lets tests stand in for the server.
const props = defineProps<{ id?: string; client?: ApiClient }>();
const router = useRouter();

type LoadState = { status: 'loading' } | { status: 'ready' } | { status: 'not-found' } | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const form = ref<SeriesForm>({ name: '', author: '', type: 'Series', expectedCount: '', description: '' });
const books = ref<SeriesBook[]>([]);
// How many books the series holds now; the Books card reports changes made on this page.
const memberCount = ref(0);
const saving = ref(false);
const deleting = ref(false);
const confirmingDelete = ref(false);
const error = ref('');
const success = ref('');
const helping = ref(false);
const helpParagraphs = [
  'The # box on each book is its position in the series. Type a whole number such as 4, or a label such as 4.5 for a novella that sits between books 4 and 5, or 1A.',
  'Books sort by the leading whole number, and the label you typed is what you see. A book labelled 4.5 sorts with book 4. Numbers below 1 are ignored, and a label with no leading number, such as II, is kept but sorts after the numbered books.',
];

const seriesId = computed(() => (props.id === undefined ? undefined : Number(props.id)));
const isNew = computed(() => seriesId.value === undefined);
const heading = computed(() => (state.value.status === 'not-found' ? 'Series not found' : isNew.value ? 'New series' : 'Edit series'));
const nameProblem = computed(() => nameError(form.value.name));
const authorProblem = computed(() => authorError(form.value.author));
// A collection has no expected size, so a count left in the hidden box must not block the save.
const countProblem = computed(() =>
  showsExpectedCount(form.value.type) ? expectedCountError(form.value.expectedCount) : undefined,
);
const descriptionProblem = computed(() => descriptionError(form.value.description));
const canSave = computed(
  () =>
    !saving.value &&
    !deleting.value &&
    !nameProblem.value &&
    !authorProblem.value &&
    !countProblem.value &&
    !descriptionProblem.value,
);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  error.value = '';
  success.value = '';
  confirmingDelete.value = false;
  const id = seriesId.value;
  if (id === undefined) {
    form.value = { name: '', author: '', type: 'Series', expectedCount: '', description: '' };
    state.value = { status: 'ready' };
    return;
  }
  state.value = { status: 'loading' };
  try {
    const { data, response } = await api().GET('/api/series/{seriesId}', { params: { path: { seriesId: id } } });
    if (data) {
      form.value = {
        name: data.name,
        author: data.author ?? '',
        type: data.type,
        expectedCount: data.expectedCount === null ? '' : String(data.expectedCount),
        description: data.description ?? '',
      };
      books.value = data.books.map(toSeriesBook);
      memberCount.value = books.value.length;
      state.value = { status: 'ready' };
    } else if (response.status === 404) {
      state.value = { status: 'not-found' };
    } else {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
    }
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

watch(() => props.id, load, { immediate: true });

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  success.value = '';
  const body = toRequest(form.value);
  try {
    const id = seriesId.value;
    if (id === undefined) {
      const { data, error: problem, response } = await api().POST('/api/series', { body });
      if (data) {
        await router.push(`/series/${data.id}/edit`);
      } else {
        error.value = problemText(problem) || `Could not save the series. The server answered ${response.status}.`;
      }
    } else {
      const { error: problem, response } = await api().PUT('/api/series/{seriesId}', {
        params: { path: { seriesId: id } },
        body,
      });
      if (response.ok) {
        success.value = 'Series saved successfully.';
      } else {
        error.value = problemText(problem) || `Could not save the series. The server answered ${response.status}.`;
      }
    }
  } catch {
    error.value = 'Could not save the series. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}

const bookCount = computed(() => {
  const n = memberCount.value;
  return n === 1 ? '1 book' : `${n} books`;
});

async function remove(deleteBooks = false) {
  const id = seriesId.value;
  if (id === undefined) return;
  deleting.value = true;
  error.value = '';
  try {
    const { error: problem, response } = await api().DELETE('/api/series/{seriesId}', {
      params: { path: { seriesId: id }, ...(deleteBooks ? { query: { deleteBooks: true } } : {}) },
    });
    if (response.ok) {
      await router.push('/series');
    } else {
      error.value = problemText(problem) || `Could not delete the series. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not delete the series. Check your connection and try again.';
  } finally {
    deleting.value = false;
  }
}
</script>

<template>
  <v-container class="series-edit">
    <div class="series-edit__header">
      <h1 class="bc-page-title">
        {{ heading }}
      </h1>
      <HelpButton
        v-if="state.status === 'ready'"
        title="Help: series order"
        @click="helping = true"
      />
    </div>

    <div
      v-if="state.status === 'loading'"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>

    <div
      v-else-if="state.status === 'not-found'"
      data-test="not-found"
    >
      <p>No series with ID {{ id }} exists.</p>
      <v-btn
        to="/series"
        variant="outlined"
        data-test="back"
      >
        Back to series
      </v-btn>
    </div>

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <v-form
      v-else
      data-test="form"
      @submit.prevent="save"
    >
      <v-alert
        v-if="success"
        type="success"
        closable
        class="mb-4"
        data-test="success"
        @click:close="success = ''"
      >
        {{ success }}
      </v-alert>

      <v-card class="mb-4">
        <v-card-title>Details</v-card-title>
        <v-card-text>
          <v-row density="compact">
            <v-col
              cols="12"
              md="6"
            >
              <v-text-field
                v-model="form.name"
                label="Name"
                :counter="nameMaxLength"
                :error-messages="nameProblem"
                data-test="name"
              />
            </v-col>
            <v-col
              cols="12"
              md="4"
            >
              <v-text-field
                v-model="form.author"
                label="Author"
                placeholder="Optional"
                :counter="authorMaxLength"
                :error-messages="authorProblem"
                data-test="author"
              />
            </v-col>
            <v-col
              cols="12"
              md="2"
            >
              <v-select
                v-model="form.type"
                :items="typeItems"
                label="Type"
                data-test="type"
              />
            </v-col>
          </v-row>
          <p
            class="series-edit__help"
            data-test="type-help"
          >
            <strong>Series</strong>: numbered, known order (e.g. Ender's Game Saga).<br>
            <strong>Collection</strong>: loose grouping (e.g. Discworld, Hercule Poirot).
          </p>
          <v-text-field
            v-if="showsExpectedCount(form.type)"
            v-model="form.expectedCount"
            type="number"
            label="Expected books"
            placeholder="Optional"
            :error-messages="countProblem"
            data-test="expected-count"
          />
          <v-textarea
            v-model="form.description"
            label="Description"
            rows="2"
            :counter="descriptionMaxLength"
            :maxlength="descriptionMaxLength"
            :error-messages="descriptionProblem"
            data-test="description"
          />
        </v-card-text>
      </v-card>

      <series-books-card
        v-if="!isNew && seriesId !== undefined"
        :key="seriesId"
        :client="api()"
        :series-id="seriesId"
        :initial-books="books"
        @count="memberCount = $event"
      />

      <v-alert
        v-if="error"
        type="error"
        class="mb-4"
        data-test="error"
      >
        {{ error }}
      </v-alert>

      <div class="series-edit__actions">
        <v-btn
          type="submit"
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="save"
        >
          {{ isNew ? 'Create series' : 'Save changes' }}
        </v-btn>
        <v-btn
          :to="isNew ? '/series' : `/series/${seriesId}`"
          variant="outlined"
          data-test="back"
        >
          {{ isNew ? 'Back to series' : 'Cancel' }}
        </v-btn>
        <div
          v-if="!isNew"
          class="series-edit__delete"
        >
          <template v-if="confirmingDelete">
            <span
              class="series-edit__confirm"
              data-test="confirm-text"
            >Delete this series?</span>
            <template v-if="memberCount > 0">
              <v-btn
                variant="outlined"
                size="small"
                :loading="deleting"
                data-test="delete-keep"
                @click="remove()"
              >
                Delete the series, keep its {{ bookCount }}
              </v-btn>
              <v-btn
                color="error"
                size="small"
                :loading="deleting"
                data-test="delete-with-books"
                @click="remove(true)"
              >
                Delete the series and its {{ bookCount }}
              </v-btn>
            </template>
            <v-btn
              v-else
              color="error"
              size="small"
              :loading="deleting"
              data-test="delete-yes"
              @click="remove()"
            >
              Yes, delete
            </v-btn>
            <v-btn
              variant="outlined"
              size="small"
              data-test="delete-cancel"
              @click="confirmingDelete = false"
            >
              Cancel
            </v-btn>
          </template>
          <v-btn
            v-else
            color="error"
            variant="outlined"
            data-test="delete"
            @click="confirmingDelete = true"
          >
            Delete series
          </v-btn>
        </div>
      </div>
    </v-form>

    <v-dialog
      v-model="helping"
      max-width="560"
    >
      <v-card data-test="help-dialog">
        <DialogTitle @close="helping = false">
          Series order
        </DialogTitle>
        <v-card-text>
          <p
            v-for="paragraph in helpParagraphs"
            :key="paragraph"
            class="series-edit__help-text"
          >
            {{ paragraph }}
          </p>
        </v-card-text>
        <v-card-actions>
          <v-btn
            variant="text"
            data-test="close-help"
            @click="helping = false"
          >
            Close
          </v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>
  </v-container>
</template>

<style scoped>
.series-edit {
  max-width: var(--bc-page-width);
  padding: var(--bc-space-20);
}

.series-edit__header {
  align-items: center;
  display: flex;
  gap: var(--bc-space-8);
}

.series-edit__help-text {
  margin-bottom: var(--bc-space-8);
}

.series-edit__help {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
  margin-bottom: var(--bc-space-16);
}

.series-edit__actions {
  align-items: center;
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
}

.series-edit__delete {
  align-items: center;
  display: flex;
  gap: var(--bc-space-8);
  margin-left: auto;
}

.series-edit__confirm {
  color: rgb(var(--v-theme-error));
  font-weight: 600;
}
</style>
