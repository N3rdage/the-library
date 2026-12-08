<script setup lang="ts">
import { ref } from 'vue';
import type { ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { failureText } from './assistantUsage';
import { problemText } from '../api/problemText';
import StatusChip from './StatusChip.vue';

type BookRow = components['schemas']['BookGenreRow'];

const props = defineProps<{ client: ApiClient; provider: components['schemas']['AIProvider'] | null }>();
// `used` follows every attempt; `answered` says whether the AI gave an answer.
const emit = defineEmits<{ used: [answered: boolean] }>();

const books = ref<BookRow[]>([]);
const loaded = ref(false);
const suggestingId = ref<number | string | null>(null);
const suggestedId = ref<number | string | null>(null);
const suggestion = ref<components['schemas']['GenreSuggestionResult'] | null>(null);
const error = ref<string | null>(null);
const loadError = ref<string | null>(null);

async function load() {
  loadError.value = null;
  try {
    const { data, error: problem, response } = await props.client.GET('/api/ai/genre-cleanup');
    if (data) {
      books.value = data.books;
      loaded.value = true;
    } else {
      loadError.value = `Could not load the books: ${problemText(problem) || `the server answered ${response.status}`}`;
    }
  } catch (e) {
    loadError.value = `Could not load the books: ${e instanceof Error ? e.message : 'could not reach the server'}`;
  }
}

async function suggest(book: BookRow) {
  suggestingId.value = book.id;
  suggestedId.value = book.id;
  suggestion.value = null;
  error.value = null;
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/genre-cleanup/{bookId}/suggestion', {
      params: { path: { bookId: Number(book.id) }, query: props.provider ? { provider: props.provider } : {} },
    });
    if (data) suggestion.value = data;
    else error.value = failureText(problem, response.status);
  } catch (e) {
    error.value = `AI request failed: ${e instanceof Error ? e.message : 'could not reach the server'}`;
  } finally {
    suggestingId.value = null;
  }
  emit('used', suggestion.value !== null);
}

const isNew = (book: BookRow, genre: string): boolean => !book.currentGenres.includes(genre);
const newGenres = (book: BookRow): string[] => (suggestion.value?.suggestedGenres ?? []).filter((g) => isNew(book, g));

async function accept(book: BookRow, genres: string[]) {
  try {
    const { data, error: problem, response } = await props.client.POST('/api/ai/genre-cleanup/{bookId}/genres', {
      params: { path: { bookId: Number(book.id) } },
      body: { genres },
    });
    if (!data) {
      error.value = `Could not add the genres: ${problemText(problem) || `the server answered ${response.status}`}`;
      return;
    }
    books.value = books.value.map((b) => (b.id === book.id ? { ...b, currentGenres: data.genres } : b));
    suggestion.value = null;
  } catch (e) {
    error.value = `Could not add the genres: ${e instanceof Error ? e.message : 'could not reach the server'}`;
  }
}

function dismiss() {
  suggestion.value = null;
  suggestedId.value = null;
  error.value = null;
}
</script>

<template>
  <v-card class="mb-4">
    <v-card-title class="d-flex flex-wrap justify-space-between align-center ga-2">
      <h2 class="bc-section-title">
        Genre cleanup
      </h2>
      <v-btn
        v-if="!loaded"
        variant="outlined"
        color="primary"
        size="small"
        data-test="load-books"
        @click="load"
      >
        Load books
      </v-btn>
    </v-card-title>
    <v-card-text>
      <v-alert
        v-if="loadError"
        type="warning"
        density="compact"
        class="mb-3"
        data-test="load-error"
      >
        {{ loadError }}
      </v-alert>
      <p
        v-if="!loaded"
        class="text-body-medium text-medium-emphasis"
      >
        Tap "Load books" to see books that could use better genre classification.
      </p>
      <p
        v-else-if="books.length === 0"
        class="text-body-medium text-medium-emphasis"
        data-test="all-genred"
      >
        All books have genres assigned.
      </p>
      <template
        v-for="(book, index) in books"
        v-else
        :key="book.id"
      >
        <v-divider
          v-if="index > 0"
          data-test="genre-divider"
        />
        <div
          class="py-3"
          data-test="genre-book"
        >
          <div class="d-flex justify-space-between align-start">
            <div class="flex-grow-1">
              <div class="font-weight-medium">
                {{ book.title }}
              </div>
              <div class="text-body-medium text-medium-emphasis">
                {{ book.author }}
              </div>
              <div class="mt-1 d-flex flex-wrap ga-1">
                <status-chip
                  v-if="book.currentGenres.length === 0"
                  color="error"
                  data-test="no-genres"
                >
                  No genres
                </status-chip>
                <v-chip
                  v-for="genre in book.currentGenres"
                  :key="genre"
                  size="small"
                  variant="outlined"
                  data-test="current-genre"
                >
                  {{ genre }}
                </v-chip>
              </div>
            </div>
            <v-btn
              variant="outlined"
              color="primary"
              size="small"
              class="ml-2"
              :loading="suggestingId === book.id"
              :disabled="suggestingId !== null"
              data-test="suggest-genres"
              @click="suggest(book)"
            >
              Suggest
            </v-btn>
          </div>

          <div
            v-if="suggestedId === book.id && suggestion"
            class="mt-2 pa-3"
            data-test="genre-suggestion"
          >
            <div class="text-body-medium font-weight-medium mb-1">
              AI suggests:
            </div>
            <div class="d-flex flex-wrap ga-1 mb-2">
              <v-chip
                v-for="genre in suggestion.suggestedGenres"
                :key="genre"
                size="small"
                :color="isNew(book, genre) ? 'success' : undefined"
                :variant="isNew(book, genre) ? 'flat' : 'outlined'"
                :data-test="isNew(book, genre) ? 'new-genre' : 'known-genre'"
              >
                {{ genre }}{{ isNew(book, genre) ? ' (new)' : '' }}
              </v-chip>
            </div>
            <div
              v-if="suggestion.reasoning"
              class="text-body-medium text-medium-emphasis mb-2"
              data-test="genre-reasoning"
            >
              {{ suggestion.reasoning }}
            </div>
            <div class="d-flex ga-2">
              <template v-if="newGenres(book).length > 0">
                <v-btn
                  color="success"
                  size="small"
                  data-test="accept-new"
                  @click="accept(book, newGenres(book))"
                >
                  Accept {{ newGenres(book).length }} new
                </v-btn>
                <v-btn
                  variant="outlined"
                  color="success"
                  size="small"
                  data-test="accept-all"
                  @click="accept(book, suggestion.suggestedGenres)"
                >
                  Accept all
                </v-btn>
              </template>
              <v-btn
                variant="outlined"
                size="small"
                data-test="dismiss-genres"
                @click="dismiss"
              >
                Dismiss
              </v-btn>
            </div>
          </div>

          <v-alert
            v-if="suggestedId === book.id && error"
            type="warning"
            density="compact"
            class="mt-2"
            data-test="genre-error"
          >
            {{ error }}
          </v-alert>
        </div>
      </template>
    </v-card-text>
  </v-card>
</template>
