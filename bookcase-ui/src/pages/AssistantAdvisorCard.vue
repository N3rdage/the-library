<script setup lang="ts">
import { computed, ref } from 'vue';
import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { failureText, scoreColor } from './assistantUsage';

const props = defineProps<{ client: ApiClient; provider: components['schemas']['AIProvider'] | null }>();
// `used` follows every attempt; `answered` says whether the AI gave an answer.
const emit = defineEmits<{ used: [answered: boolean] }>();

const query = ref('');
const advising = ref(false);
const error = ref<string | null>(null);
const result = ref<components['schemas']['BookAdvisorResult'] | null>(null);

const blank = computed(() => query.value.trim() === '');

async function advise() {
  if (blank.value || advising.value) return;
  advising.value = true;
  result.value = null;
  error.value = null;
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/advice', {
      params: { query: props.provider ? { provider: props.provider } : {} },
      body: { query: query.value.trim() },
    });
    if (data) result.value = data;
    else error.value = failureText(problem, response.status);
  } catch (e) {
    error.value = `AI request failed: ${e instanceof Error ? e.message : 'could not reach the server'}`;
  } finally {
    advising.value = false;
  }
  emit('used', result.value !== null);
}

function clear() {
  result.value = null;
  error.value = null;
  query.value = '';
}
</script>

<template>
  <v-card class="mb-4">
    <v-card-title>
      <h2 class="bc-section-title">
        Book advisor
      </h2>
    </v-card-title>
    <v-card-text>
      <div class="d-flex ga-2">
        <v-text-field
          v-model="query"
          placeholder="e.g. &quot;Dune by Frank Herbert&quot; or &quot;anything by Brandon Sanderson&quot;"
          aria-label="Book or author to assess"
          density="compact"
          hide-details
          data-test="query"
          @keyup.enter="advise"
        />
        <v-btn
          color="primary"
          :disabled="advising || blank"
          :loading="advising"
          data-test="advise"
          @click="advise"
        >
          Advise
        </v-btn>
      </div>
      <p
        class="text-body-small text-medium-emphasis mt-1"
        data-test="advisor-hint"
      >
        Ask about a book or author — the AI will assess how well it fits your reading taste. Uses Claude Opus for deeper analysis.
      </p>

      <v-alert
        v-if="error"
        type="warning"
        density="compact"
        class="mt-3"
        data-test="advisor-error"
      >
        {{ error }}
      </v-alert>

      <v-sheet
        v-if="result"
        border
        rounded
        class="pa-3 mt-3"
        data-test="advisor-result"
      >
        <div class="d-flex justify-space-between align-center mb-2">
          <span
            class="text-title-large"
            data-test="verdict"
          >{{ result.verdict }}</span>
          <v-chip
            :color="scoreColor(Number(result.suitabilityScore))"
            variant="flat"
            data-test="score"
          >
            {{ Number(result.suitabilityScore) }} / 10
          </v-chip>
        </div>
        <p
          class="mb-2"
          data-test="analysis"
        >
          {{ result.analysis }}
        </p>
        <div
          v-if="result.pros.length > 0"
          class="mb-2"
          data-test="pros"
        >
          <span class="text-body-medium font-weight-medium text-success">Pros:</span>
          <ul class="text-body-medium ml-6">
            <li
              v-for="pro in result.pros"
              :key="pro"
            >
              {{ pro }}
            </li>
          </ul>
        </div>
        <div
          v-if="result.cons.length > 0"
          class="mb-2"
          data-test="cons"
        >
          <span class="text-body-medium font-weight-medium text-error">Cons:</span>
          <ul class="text-body-medium ml-6">
            <li
              v-for="con in result.cons"
              :key="con"
            >
              {{ con }}
            </li>
          </ul>
        </div>
        <div
          v-if="result.similarInLibrary.length > 0"
          class="mb-2"
          data-test="similar"
        >
          <span class="text-body-medium font-weight-medium">Similar in your library:</span>
          <div class="d-flex flex-wrap ga-1 mt-1">
            <v-chip
              v-for="title in result.similarInLibrary"
              :key="title"
              size="small"
              variant="outlined"
            >
              {{ title }}
            </v-chip>
          </div>
        </div>
        <v-btn
          variant="outlined"
          size="small"
          data-test="clear"
          @click="clear"
        >
          Clear
        </v-btn>
      </v-sheet>
    </v-card-text>
  </v-card>
</template>
