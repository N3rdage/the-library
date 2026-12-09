<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import { formatDay } from './bookDetailFormat';
import {
  bookPairOutcomes,
  describeOutcome,
  type BookPairOutcome,
  type BookPairOutcomeDescription,
  type BookPairResult,
  type DuplicateBookSide,
} from './duplicates';

const props = defineProps<{
  lower: DuplicateBookSide;
  higher: DuplicateBookSide;
  // `client` lets tests stand in for the server.
  client?: ApiClient;
}>();

const emit = defineEmits<{ done: [result: BookPairResult] }>();

const outcome = ref<BookPairOutcome | null>(null);
const survivorId = ref(Number(props.lower.id));
const descriptions = ref<BookPairOutcomeDescription[]>([]);
const busy = ref(false);

const lowerId = computed(() => Number(props.lower.id));
const higherId = computed(() => Number(props.higher.id));
const books = computed(() => [props.lower, props.higher]);
const description = computed(() => {
  if (!outcome.value) return '';
  return describeOutcome(descriptions.value, outcome.value, survivorId.value, lowerId.value)
    || 'Could not load what this outcome will do.';
});

function api(): ApiClient {
  return props.client ?? getApiClient();
}

// A survivor or an open confirmation chosen for another pair never carries over.
watch(() => [lowerId.value, higherId.value], () => {
  survivorId.value = lowerId.value;
  outcome.value = null;
  descriptions.value = [];
});

async function choose(next: BookPairOutcome) {
  outcome.value = next;
  if (descriptions.value.length) return;
  try {
    const { data } = await api().GET('/api/duplicates/books/outcomes', {
      params: { query: { idA: lowerId.value, idB: higherId.value } },
    });
    descriptions.value = data?.descriptions ?? [];
  } catch {
    descriptions.value = [];
  }
}

async function confirm() {
  const chosen = outcome.value;
  if (!chosen || busy.value) return;
  busy.value = true;
  let result: BookPairResult;
  try {
    const { data, error, response } = await api().POST('/api/duplicates/books/resolve', {
      body: {
        idA: lowerId.value,
        idB: higherId.value,
        outcome: chosen,
        survivorId: chosen === 'NotSameBook' ? lowerId.value : survivorId.value,
      },
    });
    if (data) {
      result = { message: data.message ?? '', error: '', changed: data.changed };
    } else {
      // A refused step (409) can come after earlier steps already ran (the books
      // merged, then an edition step refused), so the page reloads, as Blazor does.
      result = {
        message: '',
        error: problemText(error) || `Could not resolve the pair. The server answered ${response.status}.`,
        changed: response.status === 409,
      };
    }
  } catch {
    result = { message: '', error: 'Could not resolve the pair. Check your connection and try again.', changed: false };
  } finally {
    busy.value = false;
    outcome.value = null;
  }
  emit('done', result);
}
</script>

<template>
  <div class="w-100">
    <div class="d-flex flex-wrap ga-2 justify-end">
      <v-btn
        v-for="item in bookPairOutcomes"
        :key="item.outcome"
        variant="outlined"
        size="small"
        :color="item.color"
        :disabled="busy"
        :data-test="`outcome-${item.outcome}`"
        @click="choose(item.outcome)"
      >
        {{ item.label }}
      </v-btn>
    </div>

    <div
      v-if="outcome"
      class="pa-2 mt-2 rounded border"
      role="group"
      aria-label="Confirm"
      data-test="confirm"
    >
      <v-radio-group
        v-if="outcome !== 'NotSameBook'"
        v-model="survivorId"
        density="compact"
        hide-details
        label="Which book stays?"
        data-test="survivors"
      >
        <v-radio
          v-for="book in books"
          :key="book.id"
          :value="Number(book.id)"
          :label="`“${book.title}” (id ${book.id}, added ${formatDay(book.dateAdded)})`"
          data-test="survivor"
        />
      </v-radio-group>
      <p
        class="text-body-medium my-2"
        data-test="description"
      >
        {{ description }}
      </p>
      <div class="d-flex ga-2 justify-end">
        <v-btn
          color="primary"
          size="small"
          :disabled="busy"
          data-test="confirm-resolve"
          @click="confirm"
        >
          Confirm
        </v-btn>
        <v-btn
          variant="outlined"
          size="small"
          :disabled="busy"
          data-test="cancel"
          @click="outcome = null"
        >
          Cancel
        </v-btn>
      </div>
    </div>
  </div>
</template>
