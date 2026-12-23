<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import BookCover from './BookCover.vue';
import CollectionStateControl from './CollectionStateControl.vue';
import RowAction from './RowAction.vue';
import { mdiPlus } from '../theme/icons';
import { runCollectionFlagging, type FlagProgress } from './collectionFlagging';

type Recon = components['schemas']['CollectionReconResult'];
type Filter = 'All' | 'Suspected' | 'NotVerified';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; recon: Recon }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const filter = ref<Filter>('All');

const filters: { value: Filter; label: string }[] = [
  { value: 'All', label: 'All' },
  { value: 'Suspected', label: 'Suspected' },
  { value: 'NotVerified', label: 'Not verified' },
];

async function load() {
  try {
    const client = props.client ?? getApiClient();
    const { data, response } = await client.GET('/api/recon/collections', {
      params: { query: filter.value === 'All' ? {} : { state: filter.value } },
    });
    state.value = data
      ? { status: 'ready', recon: data }
      : { status: 'failed', message: `The server answered ${response.status}.` };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

function setFilter(value: unknown) {
  if (!value || value === filter.value) return;
  filter.value = value as Filter;
  void load();
}

const flagging = ref(false);
const flagWaiting = ref(false);
const flagProgress = ref<FlagProgress | null>(null);
const flagError = ref('');
let stopRequested = false;
let unmounted = false;

async function startFlagging() {
  flagging.value = true;
  flagError.value = '';
  flagProgress.value = { checked: 0, flagged: 0 };
  stopRequested = false;
  const outcome = await runCollectionFlagging({
    client: props.client ?? getApiClient(),
    shouldStop: () => stopRequested,
    onProgress: (p) => (flagProgress.value = p),
    onWaiting: (w) => (flagWaiting.value = w),
  });
  flagWaiting.value = false;
  flagging.value = false;
  if (unmounted) return;
  if (outcome.status === 'failed') flagError.value = outcome.message;
  await load();
}

function stopFlagging() {
  stopRequested = true;
}

onMounted(load);
onBeforeUnmount(() => {
  unmounted = true;
  stopFlagging();
});
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Collections to check
    </h1>

    <div class="mb-3">
      <v-btn
        :disabled="flagging"
        :loading="flagging"
        data-test="flag-start"
        @click="startFlagging"
      >
        Flag probable collections
      </v-btn>
      <v-btn
        v-if="flagging"
        variant="text"
        class="ml-2"
        data-test="flag-stop"
        @click="stopFlagging"
      >
        Stop
      </v-btn>
      <p
        v-if="flagProgress"
        class="text-body-medium text-medium-emphasis mt-2"
        data-test="flag-progress"
      >
        Checked {{ flagProgress.checked }} books, flagged {{ flagProgress.flagged }}.
        <span v-if="flagWaiting">Waiting for the AI rate limit to clear.</span>
      </p>
      <v-alert
        v-if="flagError"
        type="error"
        class="mt-2"
        data-test="flag-error"
      >
        {{ flagError }}
      </v-alert>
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

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <template v-else>
      <p
        class="text-medium-emphasis mb-3"
        data-test="counts"
      >
        {{ state.recon.suspectedCount }} suspected, {{ state.recon.notVerifiedCount }} not verified
      </p>

      <v-btn-toggle
        :model-value="filter"
        mandatory
        density="comfortable"
        class="mb-3"
        data-test="filter"
        @update:model-value="setFilter"
      >
        <v-btn
          v-for="f in filters"
          :key="f.value"
          :value="f.value"
          :data-filter="f.value"
        >
          {{ f.label }}
        </v-btn>
      </v-btn-toggle>

      <p
        v-if="!state.recon.books.length"
        class="text-medium-emphasis py-3"
        data-test="empty"
      >
        Nothing is left to check.
      </p>

      <v-sheet
        v-for="book in state.recon.books"
        :key="book.id"
        elevation="1"
        class="pa-3 mb-3"
        data-test="row"
      >
        <div class="d-flex align-start ga-3">
          <router-link
            :to="{ name: 'book-detail', params: { id: String(book.id) } }"
            :aria-label="`Open ${book.title}`"
          >
            <book-cover
              :src="book.coverUrl"
              :width="48"
              :height="68"
            />
          </router-link>
          <div class="flex-grow-1">
            <router-link
              :to="{ name: 'book-detail', params: { id: String(book.id) } }"
              class="font-weight-medium text-decoration-none text-high-emphasis"
              data-test="title"
            >
              {{ book.title }}
            </router-link>
            <div
              class="text-body-medium text-medium-emphasis"
              data-test="author"
            >
              {{ book.authorName }}
            </div>
            <div class="d-flex align-center flex-wrap ga-2 mt-1">
              <v-chip
                size="small"
                :color="book.state === 'Suspected' ? 'warning' : undefined"
                variant="outlined"
                data-test="state-chip"
              >
                {{ book.state === 'Suspected' ? 'Suspected collection' : 'Not verified' }}
              </v-chip>
              <span
                class="text-body-small text-medium-emphasis"
                data-test="work-count"
              >{{ Number(book.workCount) === 1 ? '1 work' : `${book.workCount} works` }}</span>
            </div>
          </div>
        </div>
        <div class="mt-2">
          <collection-state-control
            :book-id="Number(book.id)"
            :state="book.state"
            :client="client"
            @changed="load"
          />
          <row-action
            :icon="mdiPlus"
            :to="{ name: 'book-detail', params: { id: String(book.id) }, query: { addWork: '1' } }"
            data-test="add-works"
          >
            Add works
          </row-action>
        </div>
      </v-sheet>
    </template>
  </v-container>
</template>
