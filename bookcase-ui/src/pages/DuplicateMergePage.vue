<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import BookCover from './BookCover.vue';
import {
  authorPreview,
  authorQuery,
  editionPreview,
  editionQuery,
  kindIntros,
  kindTitles,
  missingMessages,
  workPreview,
  workQuery,
  type MergeKind,
  type MergePreview,
} from './duplicateMerge';

// `client` lets tests stand in for the server.
const props = defineProps<{ kind: MergeKind; idA: number; idB: number; client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; preview: MergePreview }
  | { status: 'failed'; message: string };

const router = useRouter();
const state = ref<LoadState>({ status: 'loading' });
const winnerId = ref<number | null>(null);
const merging = ref(false);
const error = ref('');

const summary = computed(() =>
  state.value.status === 'ready' && winnerId.value !== null ? state.value.preview.summary(winnerId.value) : null);
const canMerge = computed(() =>
  state.value.status === 'ready' && !state.value.preview.incompatibility && winnerId.value !== null && !merging.value);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function preview(): Promise<MergePreview | null | undefined> {
  const params = { query: { idA: props.idA, idB: props.idB } };
  if (props.kind === 'author') {
    const { data } = await api().GET('/api/duplicates/authors/merge-preview', { params });
    return data && authorPreview(data);
  }
  if (props.kind === 'work') {
    const { data } = await api().GET('/api/duplicates/works/merge-preview', { params });
    return data && workPreview(data);
  }
  const { data } = await api().GET('/api/duplicates/editions/merge-preview', { params });
  return data && editionPreview(data);
}

async function load() {
  try {
    const result = await preview();
    if (result === undefined) state.value = { status: 'failed', message: 'The server could not load this pair.' };
    else if (result === null) state.value = { status: 'failed', message: missingMessages[props.kind] };
    else state.value = { status: 'ready', preview: result };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

async function post(winner: number, loser: number) {
  const body = { winnerId: winner, loserId: loser };
  if (props.kind === 'author') {
    const { data, error: problem, response } = await api().POST('/api/duplicates/authors/merge', { body });
    return { response, problem, query: data && authorQuery(data) };
  }
  if (props.kind === 'work') {
    const { data, error: problem, response } = await api().POST('/api/duplicates/works/merge', { body });
    return { response, problem, query: data && workQuery(data) };
  }
  const { data, error: problem, response } = await api().POST('/api/duplicates/editions/merge', { body });
  return { response, problem, query: data && editionQuery(data) };
}

async function merge() {
  if (state.value.status !== 'ready' || winnerId.value === null || !canMerge.value) return;
  const [first, second] = state.value.preview.cards;
  const loser = first.id === winnerId.value ? second.id : first.id;
  merging.value = true;
  error.value = '';
  try {
    const { response, problem, query } = await post(winnerId.value, loser);
    if (response.ok && query) await router.push({ name: 'duplicates', query });
    else error.value = problemText(problem) || `Could not merge the pair. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not merge the pair. Check your connection and try again.';
  } finally {
    merging.value = false;
  }
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      {{ kindTitles[kind] }}
    </h1>
    <p
      class="text-medium-emphasis mb-4"
      data-test="intro"
    >
      {{ kindIntros[kind] }}
    </p>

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

    <template v-else-if="state.status === 'failed'">
      <v-alert
        type="error"
        class="mb-4"
        data-test="failed"
      >
        {{ state.message }}
      </v-alert>
      <v-btn
        to="/duplicates"
        variant="outlined"
      >
        Back to duplicates
      </v-btn>
    </template>

    <template v-else-if="state.preview.incompatibility">
      <v-alert
        type="warning"
        class="mb-4"
        title="Can't merge these two directly."
        data-test="incompatible"
      >
        {{ state.preview.incompatibility }}
      </v-alert>
      <v-btn
        to="/duplicates"
        variant="outlined"
      >
        Back to duplicates
      </v-btn>
    </template>

    <template v-else>
      <v-radio-group
        v-model="winnerId"
        hide-details
      >
        <v-row>
          <v-col
            v-for="card in state.preview.cards"
            :key="card.id"
            cols="12"
            md="6"
          >
            <v-card
              variant="outlined"
              :color="winnerId === card.id ? 'primary' : undefined"
              data-test="card"
            >
              <v-card-text>
                <v-radio
                  :value="card.id"
                  :label="card.radio"
                />
                <book-cover
                  v-if="card.coverUrl"
                  :src="card.coverUrl"
                  :alt="card.coverAlt"
                  :width="100"
                  :height="140"
                  class="my-2"
                />
                <div
                  v-if="card.badge"
                  class="mb-1"
                >
                  <v-chip
                    size="x-small"
                    :color="card.badge.alias ? 'info' : undefined"
                    data-test="badge"
                  >
                    {{ card.badge.text }}
                  </v-chip>
                </div>
                <div
                  v-if="card.book"
                  class="text-body-medium"
                >
                  On book:
                  <router-link
                    :to="{ name: 'book-detail', params: { id: card.book.id } }"
                    data-test="book-link"
                  >
                    {{ card.book.title }}
                  </router-link>
                </div>
                <div
                  v-for="line in card.lines"
                  :key="line"
                  class="text-body-medium text-medium-emphasis"
                  data-test="line"
                >
                  {{ line }}
                </div>
                <div
                  v-if="card.sample"
                  class="text-body-medium mt-2"
                >
                  <div class="text-medium-emphasis">
                    {{ card.sample.label }}
                  </div>
                  <ul class="ps-4">
                    <li
                      v-for="title in card.sample.titles"
                      :key="title"
                    >
                      {{ title }}
                    </li>
                    <li
                      v-if="card.sample.more"
                      class="text-medium-emphasis"
                    >
                      …and {{ card.sample.more }} more
                    </li>
                  </ul>
                </div>
              </v-card-text>
            </v-card>
          </v-col>
        </v-row>
      </v-radio-group>

      <v-alert
        v-if="state.preview.headsUp"
        type="info"
        variant="tonal"
        class="mt-4"
        data-test="heads-up"
      >
        {{ state.preview.headsUp }}
      </v-alert>

      <v-alert
        v-if="summary"
        type="info"
        class="mt-4"
        data-test="summary"
      >
        <div><strong>Winner:</strong> {{ summary.winner }}</div>
        <div class="text-body-medium">
          {{ summary.text }}
        </div>
        <div
          v-if="summary.hints.length"
          class="text-body-medium mt-2"
          data-test="hints"
        >
          <strong>Will auto-fill from loser:</strong>
          <ul class="ps-4">
            <li
              v-for="hint in summary.hints"
              :key="hint"
            >
              {{ hint }}
            </li>
          </ul>
        </div>
      </v-alert>

      <v-alert
        v-if="error"
        type="error"
        class="mt-4"
        data-test="error"
      >
        {{ error }}
      </v-alert>

      <div class="d-flex ga-2 mt-4">
        <v-btn
          color="primary"
          :disabled="!canMerge"
          :loading="merging"
          data-test="merge"
          @click="merge"
        >
          {{ merging ? 'Merging...' : 'Merge' }}
        </v-btn>
        <v-btn
          to="/duplicates"
          variant="outlined"
          data-test="cancel"
        >
          Cancel
        </v-btn>
      </div>
    </template>
  </v-container>
</template>
