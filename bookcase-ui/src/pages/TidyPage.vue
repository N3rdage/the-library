<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import { useDisplay } from 'vuetify';
import DialogTitle from './DialogTitle.vue';
import TidyBookSummary from './TidyBookSummary.vue';
import TidyProposalCard from './TidyProposalCard.vue';
import {
  bookByProposal,
  groupByBook,
  type TidyProposalBook,
  acceptAllBody,
  acceptAllTitle,
  acceptedMessage,
  acceptFailure,
  canAcceptAll,
  dollarLimitHint,
  dollarLimitValue,
  decideFailure,
  defaultFilters,
  emptyText,
  filterQuery,
  booksLabel,
  kindItems,
  kindLabels,
  limitCaption,
  minDollarLimit,
  noKindsText,
  runInProgress,
  spendLabel,
  usageLabel,
  startLimits,
  stateItems,
  waitingShown,
  type TidyFilters,
  type TidyProposalKind,
  type TidyProposalRow,
  type TidyRunsResponse,
} from './tidy';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

const filters = reactive<TidyFilters>({ ...defaultFilters });
const rows = ref<TidyProposalRow[]>([]);
const loaded = ref(false);
const error = ref('');
const rowErrors = reactive(new Map<number, string>());
const deciding = reactive(new Set<number>());
const acceptingAll = ref(false);
const confirmOpen = ref(false);
const snackbar = reactive({ open: false, text: '', color: 'success' });

const refreshInterval = 3000;
const runInfo = ref<TidyRunsResponse>();
const startKind = ref<TidyProposalKind | null>(null);
const dollarLimit = ref<number | string | null>(0);
const bookLimit = ref(0);
const runError = ref('');
const changingRun = ref(false);
let timer: ReturnType<typeof setInterval> | undefined;

const runs = computed(() => runInfo.value?.runs ?? []);
const running = computed(() => runInProgress(runs.value));
const startItems = computed(() => (runInfo.value?.availableKinds ?? []).map((kind) => ({ title: kindLabels[kind], value: kind })));
const canStart = computed(() => startKind.value !== null && !running.value && !changingRun.value);
const books = ref<TidyProposalBook[]>([]);
const { mdAndUp } = useDisplay();
const bookOf = computed(() => bookByProposal(books.value));
const groups = computed(() => groupByBook(rows.value, books.value));
const shown = computed(() => waitingShown(rows.value));
const acceptAllEnabled = computed(() => canAcceptAll(rows.value, acceptingAll.value, deciding.size));

function api(): ApiClient {
  return props.client ?? getApiClient();
}

// The books are a nicety: a failed call leaves the summaries out and never blocks the list.
async function loadBooks() {
  try {
    const { data } = await api().GET('/api/tidy/proposals/books', { params: { query: filterQuery(filters) } });
    return data ?? [];
  } catch {
    return [];
  }
}

async function load() {
  try {
    const [{ data, response }, bookData] = await Promise.all([
      api().GET('/api/tidy/proposals', { params: { query: filterQuery(filters) } }),
      loadBooks(),
    ]);
    books.value = bookData;
    if (data) {
      rows.value = data;
      error.value = '';
    } else {
      error.value = `Could not load the suggestions. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not load the suggestions. Check your connection and try again.';
  }
  loaded.value = true;
}

function chooseKind(kind: TidyProposalKind) {
  startKind.value = kind;
  if (runInfo.value) {
    const limits = startLimits(kind, runInfo.value);
    dollarLimit.value = limits.dollarLimit;
    bookLimit.value = limits.bookLimit;
  }
}

// Loads the run history and, the first time, picks the first available kind with its limits.
async function loadRuns() {
  try {
    const { data, response } = await api().GET('/api/tidy/runs');
    if (!data) {
      runError.value = `Could not load the runs. The server answered ${response.status}.`;
      return;
    }
    runInfo.value = data;
    if (startKind.value === null && data.availableKinds.length) chooseKind(data.availableKinds[0]!);
  } catch {
    runError.value = 'Could not load the runs. Check your connection and try again.';
  }
}

// When the run that was running has ended, it may have added suggestions.
async function refreshRuns() {
  const wasRunning = running.value;
  await loadRuns();
  if (wasRunning && !running.value) await load();
}

async function changeRun(send: () => Promise<{ ok: boolean; text: string }>, failure: string) {
  if (changingRun.value) return;
  changingRun.value = true;
  try {
    const result = await send();
    runError.value = result.ok ? '' : result.text || failure;
    await loadRuns();
  } catch {
    runError.value = `${failure} Check your connection and try again.`;
  } finally {
    changingRun.value = false;
  }
}

async function startRun() {
  const kind = startKind.value;
  if (!kind || !canStart.value) return;
  await changeRun(async () => {
    const { data, error: problem, response } = await api().POST('/api/tidy/runs', {
      body: { kind, dollarLimit: dollarLimitValue(dollarLimit.value), bookLimit: bookLimit.value },
    });
    return { ok: !!data, text: problemText(problem) || `The run could not be started. The server answered ${response.status}.` };
  }, 'The run could not be started.');
}

async function stopRun(id: number) {
  await changeRun(async () => {
    const { error: problem, response } = await api().POST('/api/tidy/runs/{id}/stop', { params: { path: { id } } });
    return { ok: response.ok, text: problemText(problem) || `The run could not be stopped. The server answered ${response.status}.` };
  }, 'The run could not be stopped.');
}

function refilter() {
  rowErrors.clear();
  return load();
}

async function decide(id: number, verb: 'accept' | 'reject') {
  if (acceptingAll.value || deciding.has(id)) return;
  deciding.add(id);
  try {
    const path = verb === 'accept' ? '/api/tidy/proposals/{id}/accept' : '/api/tidy/proposals/{id}/reject';
    const { data, error: problem, response } = await api().POST(path, { params: { path: { id } } });
    if (!data) {
      rowErrors.set(id, problemText(problem) || `${decideFailure} The server answered ${response.status}.`);
    } else if (!data.succeeded) {
      rowErrors.set(id, data.error ?? decideFailure);
    } else {
      rowErrors.delete(id);
      await load();
    }
  } catch {
    rowErrors.set(id, `${decideFailure} Check your connection and try again.`);
  } finally {
    deciding.delete(id);
  }
}

async function acceptAll() {
  confirmOpen.value = false;
  const ids = shown.value.map((row) => Number(row.id));
  if (!acceptAllEnabled.value) return;
  acceptingAll.value = true;
  try {
    const { data, error: problem, response } = await api().POST('/api/tidy/proposals/accept', { body: { ids } });
    if (!data) {
      error.value = problemText(problem) || `Could not accept the suggestions. The server answered ${response.status}.`;
      return;
    }
    let accepted = 0;
    for (const result of data) {
      const id = Number(result.id);
      if (result.succeeded) {
        rowErrors.delete(id);
        accepted++;
      } else {
        rowErrors.set(id, result.error ?? acceptFailure);
      }
    }
    await load();
    const message = acceptedMessage(accepted, ids.length);
    Object.assign(snackbar, { open: true, text: message.text, color: message.color });
  } catch {
    error.value = 'Could not accept the suggestions. Check your connection and try again.';
  } finally {
    acceptingAll.value = false;
  }
}

onMounted(async () => {
  timer = setInterval(() => {
    if (running.value) void refreshRuns();
  }, refreshInterval);
  await loadRuns();
  await load();
});

onBeforeUnmount(() => clearInterval(timer));
</script>

<template>
  <v-container max-width="960">
    <div class="d-flex align-center flex-wrap ga-2 mb-3">
      <h1 class="bc-page-title flex-grow-1">
        Tidy-up
      </h1>
      <v-btn
        color="primary"
        :disabled="!acceptAllEnabled"
        data-test="accept-all"
        @click="confirmOpen = true"
      >
        Accept all shown
      </v-btn>
    </div>

    <v-card
      variant="outlined"
      class="pa-3 mb-3"
      data-test="tidy-start"
    >
      <h2 class="text-title-large mb-2">
        Start a run
      </h2>
      <p
        v-if="!startItems.length"
        class="text-medium-emphasis"
        data-test="no-kinds"
      >
        {{ noKindsText }}
      </p>
      <template v-else>
        <div class="d-flex flex-wrap ga-3 align-center">
          <v-select
            :model-value="startKind"
            :items="startItems"
            label="Kind"
            density="compact"
            hide-details
            data-test="start-kind"
            @update:model-value="chooseKind"
          />
          <v-text-field
            v-model.number="dollarLimit"
            type="number"
            label="Dollar limit"
            prefix="$"
            :min="minDollarLimit"
            :max="runInfo?.maxDollarLimit"
            step="0.5"
            density="compact"
            :hint="dollarLimitHint"
            persistent-hint
            data-test="dollar-limit"
          />
          <v-text-field
            v-model.number="bookLimit"
            type="number"
            label="Book limit"
            min="1"
            density="compact"
            hide-details
            data-test="book-limit"
          />
          <v-btn
            color="primary"
            :disabled="!canStart"
            data-test="start-run"
            @click="startRun"
          >
            Start
          </v-btn>
        </div>
        <p class="text-body-small text-medium-emphasis">
          {{ limitCaption }}
        </p>
      </template>
      <v-alert
        v-if="runError"
        type="error"
        class="mt-2"
        data-test="run-error"
      >
        {{ runError }}
      </v-alert>
      <div
        v-for="run in runs"
        :key="Number(run.id)"
        class="d-flex flex-wrap ga-2 align-center mt-2"
        data-test="tidy-run"
      >
        <span class="flex-grow-1">{{ kindLabels[run.kind] }}</span>
        <v-chip
          size="small"
          variant="outlined"
          data-test="run-state"
        >
          {{ run.state }}
        </v-chip>
        <span data-test="run-books">{{ booksLabel(run) }}</span>
        <span data-test="run-spend">{{ spendLabel(run) }}</span>
        <span data-test="run-usage">{{ usageLabel(run) }}</span>
        <span
          v-if="run.stopReason"
          class="text-medium-emphasis"
          data-test="run-reason"
        >{{ run.stopReason }}</span>
        <v-btn
          v-if="run.state === 'Running'"
          size="small"
          variant="outlined"
          :disabled="changingRun"
          data-test="stop-run"
          @click="stopRun(Number(run.id))"
        >
          Stop
        </v-btn>
      </div>
    </v-card>

    <div class="d-flex flex-wrap ga-3 mb-3">
      <v-select
        v-model="filters.kind"
        :items="kindItems"
        label="Kind"
        density="compact"
        hide-details
        data-test="kind-filter"
        @update:model-value="refilter"
      />
      <v-select
        v-model="filters.state"
        :items="stateItems"
        label="State"
        density="compact"
        hide-details
        data-test="state-filter"
        @update:model-value="refilter"
      />
    </div>

    <v-alert
      v-if="error"
      type="error"
      class="mb-3"
      data-test="error"
    >
      {{ error }}
    </v-alert>

    <div
      v-if="!loaded"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>
    <p
      v-else-if="!rows.length"
      class="text-medium-emphasis py-3"
      data-test="empty"
    >
      {{ emptyText }}
    </p>
    <template v-else-if="mdAndUp">
      <v-row
        v-for="row in rows"
        :key="Number(row.id)"
        no-gutters
        class="ga-3 flex-nowrap"
      >
        <v-col
          cols="4"
          class="flex-grow-0 pt-1"
          style="min-width: 240px"
        >
          <TidyBookSummary
            v-if="bookOf.get(Number(row.id))"
            :book="bookOf.get(Number(row.id))!"
          />
        </v-col>
        <v-col>
          <TidyProposalCard
            :row="row"
            :error="rowErrors.get(Number(row.id))"
            :disabled="deciding.has(Number(row.id)) || acceptingAll"
            @accept="decide(Number(row.id), 'accept')"
            @reject="decide(Number(row.id), 'reject')"
          />
        </v-col>
      </v-row>
    </template>
    <template v-else>
      <div
        v-for="(group, index) in groups"
        :key="group.book ? Number(group.book.bookId) : `loose-${index}`"
        data-test="tidy-group"
      >
        <v-card
          v-if="group.book"
          variant="tonal"
          class="pa-3 mb-2"
        >
          <TidyBookSummary :book="group.book" />
        </v-card>
        <TidyProposalCard
          v-for="row in group.rows"
          :key="Number(row.id)"
          :row="row"
          :error="rowErrors.get(Number(row.id))"
          :disabled="deciding.has(Number(row.id)) || acceptingAll"
          @accept="decide(Number(row.id), 'accept')"
          @reject="decide(Number(row.id), 'reject')"
        />
      </div>
    </template>

    <v-dialog
      v-model="confirmOpen"
      max-width="480"
    >
      <v-card data-test="confirm-dialog">
        <DialogTitle @close="confirmOpen = false">
          {{ acceptAllTitle(shown.length) }}
        </DialogTitle>
        <v-card-text data-test="confirm-body">
          {{ acceptAllBody(shown.length) }}
        </v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn
            data-test="confirm-cancel"
            @click="confirmOpen = false"
          >
            Cancel
          </v-btn>
          <v-btn
            color="primary"
            data-test="confirm-accept"
            @click="acceptAll"
          >
            Accept all
          </v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>

    <v-snackbar
      v-model="snackbar.open"
      :color="snackbar.color"
      data-test="snackbar"
    >
      {{ snackbar.text }}
    </v-snackbar>
  </v-container>
</template>
