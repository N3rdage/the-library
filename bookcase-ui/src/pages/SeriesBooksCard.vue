<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import type { ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import DialogTitle from './DialogTitle.vue';
import HelpButton from './HelpButton.vue';
import { orderLabel, seriesOrderHelp, sortBooks, toSeriesBook, type SeriesBook } from './seriesBooks';

// Material Design Icons "dots-vertical": the row menu's button.
const mdiDotsVertical =
  'M12,16A2,2 0 0,1 14,18A2,2 0 0,1 12,20A2,2 0 0,1 10,18A2,2 0 0,1 12,16M12,10A2,2 0 0,1 14,12A2,2 0 0,1 12,14A2,2 0 0,1 10,12A2,2 0 0,1 12,10M12,4A2,2 0 0,1 14,6A2,2 0 0,1 12,8A2,2 0 0,1 10,6A2,2 0 0,1 12,4Z';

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
        class="series-books__table"
        density="compact"
      >
        <thead>
          <tr>
            <th class="series-books__order series-books__cell">
              #
            </th>
            <th class="series-books__titlecol series-books__cell">
              Title
            </th>
            <th class="series-books__authorcol">
              Author
            </th>
            <th
              class="series-books__actions series-books__cell"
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
            <td class="series-books__cell">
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
            <td class="series-books__cell">
              <router-link
                :to="{ name: 'book-detail', params: { id: book.id } }"
                data-test="title"
              >
                {{ book.title }}
              </router-link>
              <div
                class="series-books__byline"
                data-test="byline"
              >
                {{ book.author }}
              </div>
            </td>
            <td
              class="series-books__authorcol"
              data-test="author"
            >
              {{ book.author }}
            </td>
            <td class="series-books__actions series-books__cell">
              <v-menu>
                <template #activator="{ props: activator }">
                  <v-btn
                    v-bind="activator"
                    :icon="mdiDotsVertical"
                    :aria-label="`Actions for ${book.title}`"
                    variant="text"
                    density="comfortable"
                    data-test="row-menu"
                  />
                </template>
                <v-list density="compact">
                  <v-list-item
                    title="Remove from series"
                    base-color="error"
                    data-test="remove"
                    @click="remove(book)"
                  />
                </v-list>
              </v-menu>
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

/* The order and menu columns are as wide as their content, so Title takes the
   width that is left. */
.series-books__titlecol {
  width: 100%;
}

.series-books__order,
.series-books__actions {
  white-space: nowrap;
  width: 1%;
}

.series-books__actions {
  text-align: end;
}

.series-books__byline {
  color: var(--bc-color-faded-ink);
  display: none;
  font-size: 0.75rem;
  line-height: 1.3;
}

/* Phone width: the author moves under the title (the Author column is hidden)
   and the cells give up most of their side padding, so a title gets the width
   the order box and the menu button leave. The doubled table class outranks
   Vuetify's cell padding rule. */
@media (max-width: 599px) {
  .series-books__authorcol {
    display: none;
  }

  .series-books__byline {
    display: block;
  }

  .series-books__table.series-books__table .series-books__cell {
    padding-inline: 4px;
  }
}

.series-books__input {
  border: 1px solid rgba(var(--v-border-color), 0.38);
  border-radius: 4px;
  padding: 2px 6px;
  width: 56px;
}

.series-books__help {
  margin-bottom: var(--bc-space-8);
}
</style>
