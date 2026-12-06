<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import DialogTitle from './DialogTitle.vue';
import TidyProposalCard from './TidyProposalCard.vue';
import {
  acceptAllBody,
  acceptAllTitle,
  acceptedMessage,
  acceptFailure,
  canAcceptAll,
  decideFailure,
  defaultFilters,
  emptyText,
  filterQuery,
  kindItems,
  stateItems,
  waitingShown,
  type TidyFilters,
  type TidyProposalRow,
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

const shown = computed(() => waitingShown(rows.value));
const acceptAllEnabled = computed(() => canAcceptAll(rows.value, acceptingAll.value, deciding.size));

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/tidy/proposals', { params: { query: filterQuery(filters) } });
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

onMounted(load);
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
    <template v-else>
      <TidyProposalCard
        v-for="row in rows"
        :key="Number(row.id)"
        :row="row"
        :error="rowErrors.get(Number(row.id))"
        :disabled="deciding.has(Number(row.id)) || acceptingAll"
        @accept="decide(Number(row.id), 'accept')"
        @reject="decide(Number(row.id), 'reject')"
      />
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
