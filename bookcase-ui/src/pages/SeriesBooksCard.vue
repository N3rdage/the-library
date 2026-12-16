<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import type { ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import DialogTitle from './DialogTitle.vue';
import HelpButton from './HelpButton.vue';
import { orderLabel, seriesOrderHelp, sortBooks, toSeriesBook, type SeriesBook } from './seriesBooks';

interface Candidate {
  id: number;
  title: string;
  author: string;
  currentSeriesId: number | null;
}

const props = defineProps<{ client: ApiClient; seriesId: number; initialBooks: SeriesBook[] }>();

const books = ref<SeriesBook[]>(sortBooks(props.initialBooks));
// The page's delete confirmation names how many books the series holds now.
const emit = defineEmits<{ count: [number] }>();
watch(() => books.value.length, (n) => emit('count', n));
const adding = ref(false);
const term = ref('');
const results = ref<Candidate[]>([]);
const searching = ref(false);
const addingBook = ref(false);
const error = ref('');
const helping = ref(false);
// A set can hold hundreds of volumes: the first rows show, the rest on request,
// so the page stays light on a phone.
const foldAfter = 30;
const showAll = ref(false);
const folded = computed(() => !showAll.value && books.value.length > foldAfter);
const visibleBooks = computed(() => (folded.value ? books.value.slice(0, foldAfter) : books.value));

function bookPath(bookId: number) {
  return { params: { path: { seriesId: props.seriesId, bookId } } };
}

async function search() {
  searching.value = true;
  error.value = '';
  try {
    const { data, response } = await props.client.GET('/api/series/{seriesId}/book-candidates', {
      params: { path: { seriesId: props.seriesId }, query: { q: term.value } },
    });
    if (data) {
      results.value = data.map((r) => ({
        id: Number(r.id),
        title: r.title,
        author: r.author,
        currentSeriesId: r.currentSeriesId === null ? null : Number(r.currentSeriesId),
      }));
    } else {
      error.value = `Could not search for books. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not search for books. Check your connection and try again.';
  } finally {
    searching.value = false;
  }
}

async function add(candidate: Candidate) {
  if (addingBook.value) return;
  addingBook.value = true;
  error.value = '';
  try {
    const { data, error: problem, response } = await props.client.POST(
      '/api/series/{seriesId}/books/{bookId}',
      bookPath(candidate.id),
    );
    if (data) {
      const row = toSeriesBook(data);
      books.value = sortBooks([...books.value.filter((b) => b.id !== row.id), row]);
      results.value = results.value.filter((r) => r.id !== candidate.id);
    } else {
      error.value = problemText(problem) || `Could not add the book. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not add the book. Check your connection and try again.';
  } finally {
    addingBook.value = false;
  }
}

async function setOrder(book: SeriesBook, input: HTMLInputElement) {
  const text = input.value;
  if (text.trim() === orderLabel(book)) return;
  error.value = '';
  try {
    const { data, error: problem, response } = await props.client.PUT('/api/series/{seriesId}/books/{bookId}/order', {
      ...bookPath(book.id),
      body: { order: text },
    });
    if (data) {
      const order = data.order === null ? null : Number(data.order);
      // The label equals the number when no override is stored.
      const display = data.display !== null && data.display !== String(order) ? data.display : null;
      books.value = sortBooks(
        books.value.map((b) => (b.id === book.id ? { ...b, seriesOrder: order, seriesOrderDisplay: display } : b)),
      );
    } else {
      error.value = problemText(problem) || `Could not save the order. The server answered ${response.status}.`;
      input.value = orderLabel(book);
    }
  } catch {
    error.value = 'Could not save the order. Check your connection and try again.';
    input.value = orderLabel(book);
  }
}

async function remove(book: SeriesBook) {
  error.value = '';
  try {
    const { error: problem, response } = await props.client.DELETE('/api/series/{seriesId}/books/{bookId}', bookPath(book.id));
    if (response.ok) {
      books.value = books.value.filter((b) => b.id !== book.id);
    } else {
      error.value = problemText(problem) || `Could not remove the book. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not remove the book. Check your connection and try again.';
  }
}

function onOrderChange(book: SeriesBook, event: Event) {
  void setOrder(book, event.target as HTMLInputElement);
}
</script>

<template>
  <v-card
    class="mb-4"
    data-test="books-card"
  >
    <v-card-title class="series-books__title">
      <span>Books in this series ({{ books.length }})</span>
      <HelpButton
        title="Help: series order"
        label="Help: series order"
        @click="helping = true"
      />
      <v-btn
        :to="{ path: '/series/add-set', query: { seriesId } }"
        variant="text"
        size="small"
        data-test="add-set"
      >
        Add a set
      </v-btn>
      <v-btn
        class="series-books__toggle"
        variant="outlined"
        size="small"
        data-test="toggle-add"
        @click="adding = !adding"
      >
        {{ adding ? 'Cancel' : 'Add book' }}
      </v-btn>
    </v-card-title>
    <v-card-text>
      <div
        v-if="adding"
        class="series-books__search"
        data-test="add-panel"
      >
        <div class="series-books__searchbar">
          <v-text-field
            v-model="term"
            placeholder="Search books by title or author..."
            density="compact"
            hide-details
            data-test="search"
            @keydown.enter.prevent="search"
          />
          <v-btn
            variant="outlined"
            :loading="searching"
            data-test="search-button"
            @click="search"
          >
            Search
          </v-btn>
        </div>
        <v-list
          v-if="results.length > 0"
          data-test="results"
        >
          <v-list-item
            v-for="result in results"
            :key="result.id"
            data-test="result"
          >
            <span class="series-books__name">{{ result.title }}</span>
            <span class="series-books__author">{{ result.author }}</span>
            <v-chip
              v-if="result.currentSeriesId !== null && result.currentSeriesId !== seriesId"
              size="small"
              color="warning"
              data-test="in-series"
            >
              Already in a series
            </v-chip>
            <template #append>
              <v-btn
                size="small"
                variant="outlined"
                color="success"
                :disabled="addingBook"
                data-test="add"
                @click="add(result)"
              >
                Add
              </v-btn>
            </template>
          </v-list-item>
        </v-list>
      </div>

      <p
        v-if="books.length === 0"
        class="series-books__empty"
        data-test="empty"
      >
        No books in this series yet.
      </p>
      <v-table
        v-else
        density="compact"
      >
        <thead>
          <tr>
            <th class="series-books__order">
              #
            </th>
            <th>Title</th>
            <th>Author</th>
            <th
              class="series-books__actions"
              data-test="actions-column"
            />
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="book in visibleBooks"
            :key="book.id"
            data-test="row"
          >
            <td>
              <input
                class="series-books__input"
                type="text"
                :value="orderLabel(book)"
                title="Whole number, or '4.5' for an interquel"
                aria-label="Order"
                data-test="order"
                @change="onOrderChange(book, $event)"
              >
            </td>
            <td>
              <router-link
                :to="{ name: 'book-detail', params: { id: book.id } }"
                data-test="title"
              >
                {{ book.title }}
              </router-link>
            </td>
            <td data-test="author">
              {{ book.author }}
            </td>
            <td class="series-books__actions">
              <v-btn
                size="small"
                variant="outlined"
                color="error"
                data-test="remove"
                @click="remove(book)"
              >
                Remove
              </v-btn>
            </td>
          </tr>
        </tbody>
      </v-table>
      <v-btn
        v-if="folded"
        class="mt-2"
        variant="text"
        data-test="show-all"
        @click="showAll = true"
      >
        Show all {{ books.length }} books
      </v-btn>

      <v-alert
        v-if="error"
        type="error"
        class="mt-4"
        data-test="books-error"
      >
        {{ error }}
      </v-alert>
    </v-card-text>

    <v-dialog
      v-model="helping"
      max-width="560"
    >
      <v-card data-test="help-dialog">
        <DialogTitle @close="helping = false">
          Series order
        </DialogTitle>
        <v-card-text>
          <p
            v-for="paragraph in seriesOrderHelp"
            :key="paragraph"
            class="series-books__help"
          >
            {{ paragraph }}
          </p>
        </v-card-text>
        <v-card-actions>
          <v-btn
            variant="text"
            data-test="close-help"
            @click="helping = false"
          >
            Close
          </v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>
  </v-card>
</template>

<style scoped>
.series-books__title {
  align-items: center;
  display: flex;
  gap: var(--bc-space-8);
}

.series-books__toggle {
  margin-left: auto;
}

.series-books__search {
  margin-bottom: var(--bc-space-16);
  max-width: 560px;
}

.series-books__searchbar {
  align-items: center;
  display: flex;
  gap: var(--bc-space-8);
}

.series-books__author {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
  margin: 0 var(--bc-space-8);
}

.series-books__name {
  font-weight: 600;
}

.series-books__empty {
  color: var(--bc-color-faded-ink);
}

.series-books__order {
  width: 90px;
}

/* As Blazor: the Remove column is a fixed 120px at the right edge, so Title
   and Author take the rest of the card's width. */
.series-books__actions {
  text-align: end;
  white-space: nowrap;
  width: 120px;
}

.series-books__input {
  border: 1px solid rgba(var(--v-border-color), 0.38);
  border-radius: 4px;
  padding: 2px 6px;
  width: 70px;
}

.series-books__help {
  margin-bottom: var(--bc-space-8);
}
</style>
