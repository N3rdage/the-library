<script setup lang="ts">
import { ref } from 'vue';
import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { failureText } from './assistantUsage';
import { problemText } from '../api/problemText';

const props = defineProps<{ client: ApiClient; provider: components['schemas']['AIProvider'] | null }>();
// `used` follows every attempt; `answered` says whether the AI gave an answer.
const emit = defineEmits<{ used: [answered: boolean] }>();

const suggesting = ref(false);
const error = ref<string | null>(null);
const createError = ref<string | null>(null);
const suggestion = ref<components['schemas']['CollectionSuggestionResult'] | null>(null);

async function suggest() {
  suggesting.value = true;
  suggestion.value = null;
  error.value = null;
  createError.value = null;
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/collection-suggestions', {
      params: { query: props.provider ? { provider: props.provider } : {} },
    });
    if (data) suggestion.value = data;
    else error.value = failureText(problem, response.status);
  } catch (e) {
    error.value = `AI request failed: ${e instanceof Error ? e.message : 'could not reach the server'}`;
  } finally {
    suggesting.value = false;
  }
  emit('used', suggestion.value !== null);
}

// The suggestions stay on screen either way, as on the classic page.
async function create(grouping: components['schemas']['CollectionGrouping']) {
  createError.value = null;
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/collection-suggestions/series', {
      body: {
        name: grouping.suggestedName,
        type: grouping.type,
        reasoning: grouping.reasoning,
        bookTitles: grouping.bookTitles,
      },
    });
    if (!data) {
      createError.value = problemText(problem) || `The server answered ${response.status}`;
    }
  } catch (e) {
    createError.value = e instanceof Error ? e.message : 'Could not reach the server';
  }
}

function dismiss() {
  suggestion.value = null;
  error.value = null;
  createError.value = null;
}
</script>

<template>
  <v-card class="mb-4">
    <v-card-title class="d-flex flex-wrap justify-space-between align-center ga-2">
      <h2 class="bc-section-title">
        Collection helper
      </h2>
      <v-btn
        v-if="!suggestion && !suggesting"
        variant="outlined"
        color="primary"
        size="small"
        data-test="suggest-collections"
        @click="suggest"
      >
        Suggest groupings
      </v-btn>
    </v-card-title>
    <v-card-text>
      <div
        v-if="suggesting"
        class="d-flex justify-center align-center py-3"
        data-test="suggesting-collections"
      >
        <v-progress-circular
          indeterminate
          size="20"
          color="primary"
        />
        <span class="ml-2 text-body-medium text-medium-emphasis">Analysing your library...</span>
      </div>
      <v-alert
        v-else-if="error"
        type="warning"
        density="compact"
        data-test="collection-error"
      >
        {{ error }}
      </v-alert>
      <template v-else-if="suggestion">
        <v-alert
          v-if="createError"
          type="warning"
          density="compact"
          class="mb-3"
          data-test="create-error"
        >
          {{ createError }}
        </v-alert>
        <p
          v-if="suggestion.summary"
          class="text-body-medium text-medium-emphasis mb-3"
          data-test="collection-summary"
        >
          {{ suggestion.summary }}
        </p>
        <p
          v-if="suggestion.groupings.length === 0"
          class="text-body-medium text-medium-emphasis"
          data-test="no-groupings"
        >
          No groupings suggested — your uncategorised books don't form obvious collections.
        </p>
        <div
          v-for="grouping in suggestion.groupings"
          :key="grouping.suggestedName"
          class="pa-3 mb-3"
          data-test="grouping"
        >
          <div class="d-flex justify-space-between align-start mb-2">
            <div>
              <span class="font-weight-medium">{{ grouping.suggestedName }}</span>
              <v-chip
                size="small"
                variant="outlined"
                class="ml-1"
                data-test="grouping-type"
              >
                {{ grouping.type }}
              </v-chip>
            </div>
            <v-btn
              color="success"
              size="small"
              data-test="create"
              @click="create(grouping)"
            >
              Create
            </v-btn>
          </div>
          <div class="text-body-medium text-medium-emphasis mb-2">
            {{ grouping.reasoning }}
          </div>
          <div class="d-flex flex-wrap ga-1">
            <v-chip
              v-for="title in grouping.bookTitles"
              :key="title"
              size="small"
              variant="outlined"
              data-test="grouping-title"
            >
              {{ title }}
            </v-chip>
          </div>
        </div>
        <div class="mt-2 d-flex ga-2">
          <v-btn
            variant="outlined"
            size="small"
            data-test="dismiss-collections"
            @click="dismiss"
          >
            Dismiss
          </v-btn>
          <v-btn
            variant="outlined"
            color="primary"
            size="small"
            data-test="refresh-collections"
            @click="suggest"
          >
            Refresh
          </v-btn>
        </div>
      </template>
      <p
        v-else
        class="text-body-medium text-medium-emphasis"
      >
        Tap "Suggest groupings" to have AI analyse uncategorised books and suggest series/collection groupings.
      </p>
    </v-card-text>
  </v-card>
</template>
