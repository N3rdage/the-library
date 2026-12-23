<script setup lang="ts">
import { ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';

type CollectionState = components['schemas']['BookCollectionState'];
type Choice = Extract<CollectionState, 'NotVerified' | 'Verified' | 'NotACollection'>;

// The three answers a person can give about whether a book is a collection,
// with the current one marked. Used by a recon row and by the book page, which
// both let any answer be changed later. A missing state counts as nothing said.
const props = defineProps<{ bookId: number; state?: CollectionState; client?: ApiClient }>();
const emit = defineEmits<{ changed: [state: Choice] }>();

const choices: { value: Choice; label: string }[] = [
  { value: 'NotVerified', label: 'A collection, not verified yet' },
  { value: 'Verified', label: 'A collection, and its works are right' },
  { value: 'NotACollection', label: 'Not a collection' },
];

const saving = ref(false);
const error = ref('');

async function choose(choice: Choice) {
  if (saving.value || choice === props.state) return;
  saving.value = true;
  error.value = '';
  try {
    const client = props.client ?? getApiClient();
    const { response, error: problem } = await client.PUT('/api/books/{bookId}/collection-state', {
      params: { path: { bookId: props.bookId } },
      body: { state: choice },
    });
    if (response.ok) emit('changed', choice);
    else error.value = problemText(problem) || `Could not save the choice. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not save the choice. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <div data-test="collection-state">
    <div
      v-if="state === 'Suspected'"
      class="text-body-small text-medium-emphasis mb-1"
      data-test="suspected-note"
    >
      This looks like a collection, but nobody has said so yet.
    </div>
    <div
      class="d-flex flex-wrap ga-1"
      role="group"
      aria-label="Is this book a collection?"
    >
      <v-btn
        v-for="choice in choices"
        :key="choice.value"
        size="small"
        :variant="state === choice.value ? 'flat' : 'outlined'"
        :color="state === choice.value ? 'primary' : undefined"
        :aria-pressed="state === choice.value"
        :disabled="saving"
        data-test="choice"
        :data-choice="choice.value"
        @click="choose(choice.value)"
      >
        {{ choice.label }}
      </v-btn>
    </div>
    <div
      v-if="error"
      class="text-error text-body-small mt-1"
      data-test="choice-error"
    >
      {{ error }}
    </div>
  </div>
</template>
