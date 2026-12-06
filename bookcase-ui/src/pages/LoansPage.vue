<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import LendDialog from './LendDialog.vue';
import { mdiCalendar } from '../theme/icons';
import { formatDay } from './bookDetailFormat';
import {
  bookCountLabel,
  borrowerCalendarHref,
  dueLabel,
  groupByBorrower,
  hasDueDate,
  loanCalendarHref,
  type BorrowerLoans,
} from './openLoans';
import { problemText } from '../api/problemText';

type LoanHistoryRow = components['schemas']['LoanHistoryRow'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const groups = ref<BorrowerLoans[]>([]);
// A refused return, shown directly under the header.
const error = ref('');
// Loans with a return in flight, so a second press cannot send another.
const returning = ref<number[]>([]);

const historyPanel = ref<number | undefined>(undefined);
const history = ref<LoanHistoryRow[]>([]);
const historyLoaded = ref(false);
const historyFailed = ref('');

const lendOpen = ref(false);
// The success line after a lend, shown under the header.
const notice = ref('');

const loanGone = 'That loan no longer exists; the list has been reloaded.';

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/loans');
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    groups.value = groupByBorrower(data);
    state.value = { status: 'ready' };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

async function loadHistory() {
  historyFailed.value = '';
  try {
    const { data, response } = await api().GET('/api/loans/history');
    if (!data) {
      historyFailed.value = `The server answered ${response.status}.`;
      return;
    }
    history.value = data;
    historyLoaded.value = true;
  } catch {
    historyFailed.value = 'Could not reach the server. Check your connection and try again.';
  }
}

// Loaded the first time the panel opens; later opens keep what is loaded.
async function onHistoryToggled(panel: unknown) {
  historyPanel.value = panel as number | undefined;
  if (panel !== undefined && !historyLoaded.value) await loadHistory();
}

async function returnLoan(loanId: number) {
  if (returning.value.includes(loanId)) return;
  error.value = '';
  returning.value = [...returning.value, loanId];
  let returned = false;
  try {
    const { response, error: problem } = await api().POST('/api/loans/{loanId}/return', { params: { path: { loanId } } });
    returned = response.ok;
    if (!returned) {
      error.value = (response.status === 404 && loanGone)
        || problemText(problem)
        || `Could not return the loan. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not return the loan. Check your connection and try again.';
  } finally {
    returning.value = returning.value.filter((id) => id !== loanId);
  }
  if (returned) {
    for (const group of groups.value) group.loans = group.loans.filter((l) => Number(l.loanId) !== loanId);
    groups.value = groups.value.filter((g) => g.loans.length > 0);
    if (historyLoaded.value) await loadHistory();
  } else {
    await load();
  }
}

async function onLent(message: string) {
  notice.value = message;
  await load();
  if (historyLoaded.value) await loadHistory();
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <div class="d-flex align-center ga-2 flex-wrap">
      <h1 class="bc-page-title">
        On loan
      </h1>
      <v-spacer />
      <v-btn
        color="primary"
        data-test="lend-book"
        @click="lendOpen = true"
      >
        Lend a book
      </v-btn>
    </div>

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

    <div
      v-else-if="!groups.length"
      class="text-medium-emphasis py-3"
      data-test="empty"
    >
      <p>Nothing is out on loan.</p>
      <p>
        To lend a book, use the Lend a book button above: choose the book, then enter who is borrowing it. You can also press Lend on a book's own page.
      </p>
    </div>

    <template v-else>
      <v-sheet
        v-for="group in groups"
        :key="group.borrowerName"
        elevation="1"
        class="pa-3 mb-3"
        data-test="group"
      >
        <div class="d-flex align-center ga-2 mb-1">
          <h2
            class="bc-section-title"
            data-test="borrower"
          >
            {{ group.borrowerName }}
          </h2>
          <v-chip
            size="small"
            variant="outlined"
            data-test="count"
          >
            {{ bookCountLabel(group.loans.length) }}
          </v-chip>
          <v-spacer />
          <v-btn
            v-if="hasDueDate(group.loans)"
            :href="borrowerCalendarHref(group.borrowerName)"
            download
            variant="text"
            color="primary"
            size="small"
            :prepend-icon="mdiCalendar"
            data-test="calendar-all"
          >
            Add all to calendar
          </v-btn>
        </div>

        <div
          v-for="loan in group.loans"
          :key="loan.loanId"
          class="d-flex align-start ga-3 py-2"
          data-test="loan"
        >
          <router-link
            :to="{ name: 'book-detail', params: { id: String(loan.bookId) } }"
            :aria-label="`Open ${loan.title}`"
            data-test="cover-link"
          >
            <v-img
              v-if="loan.coverUrl"
              :src="loan.coverUrl"
              alt=""
              width="48"
              height="68"
              cover
              class="rounded"
              data-test="cover"
            />
            <v-sheet
              v-else
              width="48"
              height="68"
              border
              class="d-flex align-center justify-center rounded text-caption text-medium-emphasis"
              data-test="cover-none"
            >
              --
            </v-sheet>
          </router-link>
          <div class="flex-grow-1">
            <router-link
              :to="{ name: 'book-detail', params: { id: String(loan.bookId) } }"
              class="font-weight-medium text-decoration-none text-high-emphasis"
              data-test="title"
            >
              {{ loan.title }}
            </router-link>
            <v-chip
              v-if="loan.copyLabel"
              size="x-small"
              variant="outlined"
              class="ml-2"
              data-test="copy-label"
            >
              {{ loan.copyLabel }}
            </v-chip>
            <div
              v-if="loan.author"
              class="text-body-2 text-medium-emphasis"
              data-test="author"
            >
              {{ loan.author }}
            </div>
            <div class="d-flex align-center flex-wrap ga-1 mt-1 text-caption text-medium-emphasis">
              <span data-test="since">since {{ formatDay(loan.lentOn) }}</span>
              <span>·</span>
              <span data-test="due">{{ dueLabel(loan.dueOn) }}</span>
              <v-chip
                v-if="loan.isOverdue"
                size="small"
                color="error"
                variant="flat"
                data-test="overdue"
              >
                Overdue
              </v-chip>
            </div>
          </div>
          <v-btn
            v-if="loan.dueOn"
            :href="loanCalendarHref(loan.loanId)"
            :download="`loan-${loan.loanId}.ics`"
            :icon="mdiCalendar"
            variant="text"
            color="primary"
            size="small"
            title="Add to calendar"
            :aria-label="`Add the return of ${loan.title} to your calendar`"
            data-test="calendar"
          />
          <v-btn
            variant="outlined"
            color="primary"
            size="small"
            :disabled="returning.includes(Number(loan.loanId))"
            data-test="return"
            @click="returnLoan(Number(loan.loanId))"
          >
            Returned
          </v-btn>
        </div>
      </v-sheet>
    </template>

    <v-expansion-panels
      :model-value="historyPanel"
      class="mt-4"
      data-test="history"
      @update:model-value="onHistoryToggled"
    >
      <v-expansion-panel :value="0">
        <v-expansion-panel-title>
          <h2 class="bc-section-title">
            History
          </h2>
        </v-expansion-panel-title>
        <v-expansion-panel-text>
          <v-alert
            v-if="historyFailed"
            type="error"
            data-test="history-failed"
          >
            {{ historyFailed }}
          </v-alert>
          <div
            v-else-if="!historyLoaded"
            class="d-flex justify-center py-3"
            data-test="history-loading"
          >
            <v-progress-circular
              indeterminate
              size="24"
              color="primary"
            />
          </div>
          <p
            v-else-if="!history.length"
            class="text-medium-emphasis"
            data-test="history-empty"
          >
            No returned loans yet.
          </p>
          <template v-else>
            <div
              v-for="row in history"
              :key="row.loanId"
              class="py-2"
              data-test="history-row"
            >
              <router-link
                :to="{ name: 'book-detail', params: { id: String(row.bookId) } }"
                class="font-weight-medium text-decoration-none text-high-emphasis"
                data-test="history-title"
              >
                {{ row.title }}
              </router-link>
              <div class="text-body-2 text-medium-emphasis">
                {{ row.borrowerName }}
              </div>
              <div class="text-caption text-medium-emphasis">
                lent {{ formatDay(row.lentOn) }} · returned {{ formatDay(row.returnedOn) }}
              </div>
            </div>
          </template>
        </v-expansion-panel-text>
      </v-expansion-panel>
    </v-expansion-panels>

    <LendDialog
      v-model="lendOpen"
      :copies="[]"
      :initial-copy-id="null"
      searchable
      :client="client"
      @lent="onLent"
    />
  </v-container>
</template>
