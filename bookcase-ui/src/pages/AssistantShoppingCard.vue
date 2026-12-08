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
const suggestion = ref<components['schemas']['ShoppingSuggestionResult'] | null>(null);
const addErrors = ref<Record<string, string>>({});

const recKey = (rec: components['schemas']['BookRecommendation']) => `${rec.title}|${rec.author}`;

async function suggest() {
  suggesting.value = true;
  suggestion.value = null;
  error.value = null;
  addErrors.value = {};
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/shopping-suggestions', {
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

// A book already on the wishlist is a quiet no-op on the server; a failure shows on that recommendation.
async function addToList(rec: components['schemas']['BookRecommendation']) {
  const key = recKey(rec);
  addErrors.value = { ...addErrors.value, [key]: '' };
  let reason: string | null = null;
  try {
    const { error: problem, response } = await props.client.POST('/api/ai/shopping-suggestions/wishlist', {
      body: { title: rec.title, author: rec.author },
    });
    if (problem) reason = problemText(problem) || `the server answered ${response.status}`;
  } catch (e) {
    reason = e instanceof Error ? e.message : 'could not reach the server';
  }
  if (reason) addErrors.value = { ...addErrors.value, [key]: `Could not add to the wishlist: ${reason}` };
}

function dismiss() {
  suggestion.value = null;
  error.value = null;
  addErrors.value = {};
}
</script>

<template>
  <v-card class="mb-4">
    <v-card-title class="d-flex flex-wrap justify-space-between align-center ga-2">
      <h2 class="bc-section-title">
        Shopping suggestions
      </h2>
      <v-btn
        v-if="!suggestion && !suggesting"
        variant="outlined"
        color="primary"
        size="small"
        data-test="suggest"
        @click="suggest"
      >
        What should I look for?
      </v-btn>
    </v-card-title>
    <v-card-text>
      <div
        v-if="suggesting"
        class="d-flex justify-center align-center py-3"
        data-test="suggesting"
      >
        <v-progress-circular
          indeterminate
          size="20"
          color="primary"
        />
        <span class="ml-2 text-body-medium text-medium-emphasis">Analysing your reading patterns...</span>
      </div>
      <v-alert
        v-else-if="error"
        type="warning"
        density="compact"
        data-test="shopping-error"
      >
        {{ error }}
      </v-alert>
      <template v-else-if="suggestion">
        <p
          v-if="suggestion.summary"
          class="text-body-medium text-medium-emphasis mb-3"
          data-test="summary"
        >
          {{ suggestion.summary }}
        </p>
        <p
          v-if="suggestion.recommendations.length === 0"
          class="text-body-medium text-medium-emphasis"
          data-test="none"
        >
          No suggestions at this time.
        </p>
        <div
          v-for="rec in suggestion.recommendations"
          :key="recKey(rec)"
          class="py-2"
          data-test="recommendation"
        >
          <div class="d-flex ga-3 align-start">
            <div class="flex-grow-1">
              <div class="font-weight-medium">
                {{ rec.title }}
              </div>
              <div class="text-body-medium text-medium-emphasis">
                {{ rec.author }}
              </div>
              <div class="text-body-medium text-medium-emphasis mt-1">
                {{ rec.reasoning }}
              </div>
              <v-chip
                v-if="rec.seriesContext"
                size="small"
                variant="outlined"
                class="mt-1"
                data-test="series-context"
              >
                {{ rec.seriesContext }}
              </v-chip>
            </div>
            <v-btn
              variant="outlined"
              color="success"
              size="small"
              title="Add to shopping list"
              data-test="add"
              @click="addToList(rec)"
            >
              + List
            </v-btn>
          </div>
          <v-alert
            v-if="addErrors[recKey(rec)]"
            type="warning"
            density="compact"
            class="mt-2"
            data-test="add-error"
          >
            {{ addErrors[recKey(rec)] }}
          </v-alert>
        </div>
        <div class="mt-2 d-flex ga-2">
          <v-btn
            variant="outlined"
            size="small"
            data-test="dismiss"
            @click="dismiss"
          >
            Dismiss
          </v-btn>
          <v-btn
            variant="outlined"
            color="primary"
            size="small"
            data-test="refresh"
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
        Tap "What should I look for?" to get book recommendations based on your library and reading patterns.
      </p>
    </v-card-text>
  </v-card>
</template>
