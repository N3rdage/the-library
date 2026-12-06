<script setup lang="ts">
import { computed, onErrorCaptured, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import DuplicatePairCard from './DuplicatePairCard.vue';
import { mergeNotice } from './duplicateMerge';
import {
  activePairs,
  dismissedMessage,
  dismissedPairs,
  dismissedToggleLabel,
  tabs,
  unignoredMessage,
  type BookPairResult,
  type DuplicateReport,
  type DuplicateTab,
} from './duplicates';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'failed'; message: string };

const route = useRoute();
const state = ref<LoadState>({ status: 'loading' });
const report = ref<DuplicateReport>({ authors: [], works: [], books: [], editions: [] });
const activeTab = ref<DuplicateTab>('authors');
const showDismissed = ref<Record<DuplicateTab, boolean>>({ authors: false, works: false, books: false, editions: false });
const explainerOpen = ref(false);
const notice = ref('');
const error = ref('');
const busy = ref(false);

const spec = computed(() => tabs.find((tab) => tab.key === activeTab.value)!);
const pairs = computed(() => report.value[activeTab.value]);
const active = computed(() => activePairs(pairs.value));
const dismissed = computed(() => dismissedPairs(pairs.value));

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/duplicates');
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    report.value = data;
    state.value = { status: 'ready' };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

// Runs one change, then reloads so the lists match the server.
async function change(send: () => Promise<{ response: Response; error?: unknown }>, success: string, failure: string) {
  if (busy.value) return;
  busy.value = true;
  notice.value = '';
  error.value = '';
  try {
    const { response, error: problem } = await send();
    if (response.ok) {
      notice.value = success;
      await load();
    } else {
      error.value = problemText(problem) || `${failure} The server answered ${response.status}.`;
    }
  } catch {
    error.value = `${failure} Check your connection and try again.`;
  } finally {
    busy.value = false;
  }
}

function dismiss(pair: { lower: { id: number | string }; higher: { id: number | string } }) {
  return change(
    () => api().POST('/api/duplicates/dismissals', {
      body: { type: spec.value.type, idA: Number(pair.lower.id), idB: Number(pair.higher.id), note: null },
    }),
    dismissedMessage,
    'Could not dismiss the pair.',
  );
}

function unignore(id: number | string) {
  return change(
    () => api().DELETE('/api/duplicates/dismissals/{id}', { params: { path: { id: Number(id) } } }),
    unignoredMessage,
    'Could not un-ignore the pair.',
  );
}

async function resolved(result: BookPairResult) {
  notice.value = result.message;
  error.value = result.error;
  if (result.changed) await load();
}

// A pair that cannot be drawn shows an error for its tab; the other tabs keep rendering.
onErrorCaptured((err) => {
  console.error(err);
  error.value = `The ${spec.value.label} tab could not be shown.`;
  return false;
});

onMounted(() => {
  const merged = mergeNotice(route.query);
  if (merged) {
    activeTab.value = merged.tab;
    notice.value = merged.message;
  }
  return load();
});
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Duplicates
    </h1>

    <v-btn
      variant="text"
      size="small"
      class="px-0 mb-2"
      :aria-expanded="explainerOpen"
      data-test="explainer-toggle"
      @click="explainerOpen = !explainerOpen"
    >
      {{ explainerOpen ? '▾' : '▸' }} About this page
    </v-btn>
    <p
      v-if="explainerOpen"
      class="text-medium-emphasis mb-4"
      data-test="explainer"
    >
      Candidate duplicate pairs detected across Authors, Works, Books, and Editions.
      Authors match either on normalised full name or on shared surname + first-name
      initial (so "Doug Preston" / "Douglas Preston" / "D Preston" surface together).
      Works, Books, and Editions need an exact match after normalisation — edit a
      name or title to line them up if one you expect is missing. Author, work and
      edition pairs can be merged or dismissed. A book pair has four outcomes:
      captured twice by mistake, the same book with two copies, different
      editions, or not the same book. A dismissed pair can be un-ignored later.
    </p>

    <v-alert
      v-if="notice"
      type="success"
      density="compact"
      closable
      class="mb-4"
      data-test="notice"
      @click:close="notice = ''"
    >
      {{ notice }}
    </v-alert>

    <v-alert
      v-if="error"
      type="error"
      class="mb-4"
      data-test="error"
    >
      {{ error }}
    </v-alert>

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
      <v-tabs
        v-model="activeTab"
        class="mb-3"
      >
        <v-tab
          v-for="tab in tabs"
          :key="tab.key"
          :value="tab.key"
          data-test="tab"
        >
          {{ tab.label }}
          <v-chip
            size="x-small"
            class="ml-2"
            data-test="tab-count"
          >
            {{ activePairs(report[tab.key]).length }}
          </v-chip>
        </v-tab>
      </v-tabs>

      <p
        v-if="!active.length"
        class="text-medium-emphasis"
        data-test="empty"
      >
        {{ spec.empty }}
      </p>
      <DuplicatePairCard
        v-for="pair in active"
        :key="`${pair.lower.id}-${pair.higher.id}`"
        :tab="activeTab"
        :spec="spec"
        :pair="pair"
        :busy="busy"
        :client="client"
        @dismiss="dismiss(pair)"
        @resolved="resolved"
      />

      <div class="mt-4 pt-3 bc-dismissed">
        <v-btn
          variant="outlined"
          size="small"
          data-test="toggle-dismissed"
          @click="showDismissed[activeTab] = !showDismissed[activeTab]"
        >
          {{ dismissedToggleLabel(spec, showDismissed[activeTab], dismissed.length) }}
        </v-btn>
        <div
          v-if="showDismissed[activeTab]"
          class="mt-3"
        >
          <DuplicatePairCard
            v-for="pair in dismissed"
            :key="pair.dismissed!.ignoredDuplicateId"
            :tab="activeTab"
            :spec="spec"
            :pair="pair"
            :busy="busy"
            @unignore="unignore(pair.dismissed!.ignoredDuplicateId)"
          />
        </div>
      </div>
    </template>
  </v-container>
</template>

<style scoped>
.bc-dismissed {
  border-top: 1px solid rgba(var(--v-border-color), var(--v-border-opacity));
}
</style>
