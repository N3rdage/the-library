<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { shelfDetail } from './shelfOrder';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type ShelfBook = {
  bookId: number | string;
  title: string;
  shelvedAs: null | string;
  seriesName: null | string;
  seriesOrderLabel: null | string;
  firstPublishedYear: null | number | string;
  alsoIn: string[];
};
type ShelfGroup = { genre: string; books: ShelfBook[] };
type ShelfView = { totalBooks: number | string; booksWithSeveralGenres: number | string; groups: ShelfGroup[] };

const view = ref<ShelfView | null>(null);
const error = ref('');

async function load() {
  try {
    const client = props.client ?? getApiClient();
    const { data, response } = await client.GET('/api/shelf-order');
    if (data) view.value = data;
    else error.value = `Could not load the shelf order. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not load the shelf order. Check your connection and try again.';
  }
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Shelf order
    </h1>

    <v-alert
      v-if="error"
      type="error"
      class="mb-3"
      data-test="error"
    >
      {{ error }}
    </v-alert>
    <div
      v-else-if="!view"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>
    <template v-else>
      <p
        class="text-body-medium mb-1"
        data-test="help-groups"
      >
        Books sit under the top-level genre of their first work; a book with several top-level genres sits under the
        alphabetically first ({{ view.booksWithSeveralGenres }} of {{ view.totalBooks }} books, marked "also").
      </p>
      <p
        class="text-body-medium mb-4"
        data-test="help-order"
      >
        Within a genre: author surname, then series and number, then year first published, then title.
      </p>

      <p
        v-if="!view.groups.length"
        data-test="empty"
      >
        No books yet.
      </p>

      <section
        v-for="group in view.groups"
        :key="group.genre"
        class="mb-4"
        data-test="group"
      >
        <h2 class="text-title-large mb-1">
          {{ group.genre }} ({{ group.books.length }})
        </h2>
        <ol class="pl-6">
          <li
            v-for="book in group.books"
            :key="Number(book.bookId)"
            class="mb-1"
            data-test="book"
          >
            <span v-if="book.shelvedAs !== null">{{ book.shelvedAs }} — </span>
            <router-link
              :to="{ name: 'book-detail', params: { id: Number(book.bookId) } }"
              class="font-weight-bold"
            >
              {{ book.title }}
            </router-link>
            <span
              class="text-medium-emphasis"
              data-test="detail"
            >{{ ' ' + shelfDetail(book) }}</span>
            <span
              v-if="book.alsoIn.length"
              class="text-medium-emphasis text-body-small"
              data-test="also"
            > also {{ book.alsoIn.join(', ') }}</span>
          </li>
        </ol>
      </section>
    </template>
  </v-container>
</template>
