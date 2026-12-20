<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import BookCover from './BookCover.vue';
import { orderLabel } from './seriesBooks';
import { illustratedByText, mergeRows, metaText, toHeader, toPageBook, type PageHeader, type SeriesRow } from './seriesReading';

// `id` is the route's :id; `client` lets tests stand in for the server.
const props = defineProps<{ id: string; client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; header: PageHeader; rows: SeriesRow[] }
  | { status: 'not-found' }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const heading = computed(() => (state.value.status === 'ready' ? state.value.header.name : state.value.status === 'not-found' ? 'Series not found' : 'Series'));

async function load() {
  state.value = { status: 'loading' };
  try {
    const { data, response } = await (props.client ?? getApiClient()).GET('/api/series/{seriesId}/page', {
      params: { path: { seriesId: Number(props.id) } },
    });
    if (data) {
      state.value = {
        status: 'ready',
        header: toHeader(data),
        rows: mergeRows(data.books.map(toPageBook), data.missingOrders.map(Number)),
      };
    } else if (response.status === 404) {
      state.value = { status: 'not-found' };
    } else {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
    }
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

watch(() => props.id, load, { immediate: true });
</script>

<template>
  <v-container class="series-page">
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

    <div
      v-else-if="state.status === 'not-found'"
      data-test="not-found"
    >
      <h1 class="bc-page-title">
        {{ heading }}
      </h1>
      <p>This series was not found.</p>
      <v-btn
        to="/series"
        variant="outlined"
        data-test="back"
      >
        Back to series
      </v-btn>
    </div>

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <template v-else>
      <header
        class="series-page__header"
        data-test="header"
      >
        <div class="series-page__title">
          <h1 class="bc-page-title series-page__name">
            {{ state.header.name }}
          </h1>
          <v-btn
            :to="`/series/${state.header.id}/edit`"
            variant="outlined"
            size="small"
            data-test="edit"
          >
            Edit
          </v-btn>
        </div>
        <p
          class="series-page__facts"
          data-test="facts"
        >
          <span data-test="type">{{ state.header.type }}</span>
          <span data-test="owned"> &middot; {{ state.header.owned }}</span>
        </p>
        <p
          v-if="state.header.missing"
          class="series-page__facts"
          data-test="missing"
        >
          Missing: {{ state.header.missing }}
        </p>
        <p
          v-if="state.header.publisher || state.header.years"
          class="series-page__facts"
          data-test="published"
        >
          <span
            v-if="state.header.publisher"
            data-test="publisher"
          >{{ state.header.publisher }}</span>
          <span v-if="state.header.publisher && state.header.years"> &middot; </span>
          <span
            v-if="state.header.years"
            data-test="years"
          >{{ state.header.years }}</span>
        </p>
        <p
          v-if="state.header.people.length"
          class="series-page__facts"
          data-test="people"
        >
          By {{ state.header.people.join(', ') }}
        </p>
        <div
          v-if="state.header.description.length"
          class="series-page__description"
          data-test="description"
        >
          <p
            v-for="(paragraph, index) in state.header.description"
            :key="index"
          >
            {{ paragraph }}
          </p>
        </div>
      </header>

      <p
        v-if="state.rows.length === 0"
        class="series-page__facts"
        data-test="empty"
      >
        No books in this series yet.
      </p>
      <ul
        v-else
        class="series-page__books"
        data-test="books"
      >
        <li
          v-for="row in state.rows"
          :key="row.kind === 'book' ? `b${row.book.id}` : `g${row.order}`"
        >
          <div
            v-if="row.kind === 'gap'"
            class="series-page__row series-page__gap"
            data-test="gap"
          >
            <span class="series-page__gap-box" />
            <span class="series-page__text">#{{ row.order }} missing</span>
          </div>
          <router-link
            v-else
            :to="`/books/${row.book.id}`"
            class="series-page__row series-page__book"
            data-test="book"
          >
            <BookCover
              :src="row.book.coverUrl"
              :width="48"
              :height="68"
            />
            <span class="series-page__text">
              <span
                class="series-page__book-title"
                data-test="book-title"
              >
                {{ orderLabel(row.book) ? `#${orderLabel(row.book)} ` : '' }}{{ row.book.title }}
              </span>
              <span
                v-if="row.book.author"
                class="series-page__meta"
                data-test="book-people"
              >{{ row.book.author }}</span>
              <span
                v-if="row.book.illustrators.length > 0"
                class="series-page__meta"
                data-test="book-illustrators"
              >{{ illustratedByText(row.book.illustrators) }}</span>
              <span
                v-if="metaText(row.book)"
                class="series-page__meta"
                data-test="book-meta"
              >{{ metaText(row.book) }}</span>
            </span>
          </router-link>
        </li>
      </ul>
    </template>
  </v-container>
</template>

<style scoped>
.series-page {
  max-width: var(--bc-page-width);
  padding: var(--bc-space-20);
}

.series-page__header {
  margin-bottom: var(--bc-space-16);
}

.series-page__title {
  align-items: center;
  display: flex;
  gap: var(--bc-space-8);
  justify-content: space-between;
}

.series-page__name {
  min-width: 0;
  overflow-wrap: anywhere;
}

.series-page__facts {
  color: var(--bc-color-faded-ink);
  margin-bottom: var(--bc-space-4);
  overflow-wrap: anywhere;
}

.series-page__description {
  margin-top: var(--bc-space-12);
  overflow-wrap: anywhere;
}

.series-page__description p {
  margin-bottom: var(--bc-space-8);
  white-space: pre-line;
}

.series-page__books {
  list-style: none;
  margin: 0;
  padding: 0;
}

.series-page__row {
  align-items: center;
  border-bottom: 1px solid var(--bc-color-aged-parchment);
  color: var(--bc-color-ink);
  display: flex;
  gap: var(--bc-space-12);
  padding: var(--bc-space-8) 0;
  text-decoration: none;
}

.series-page__text {
  display: flex;
  flex: 1 1 0;
  flex-direction: column;
  min-width: 0;
  overflow-wrap: anywhere;
}

.series-page__book-title {
  font-weight: 600;
}

.series-page__meta {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
}

.series-page__gap {
  color: var(--bc-color-faded-ink);
  font-style: italic;
}

.series-page__gap-box {
  border: 1px dashed var(--bc-color-aged-parchment);
  border-radius: var(--bc-radius);
  flex: 0 0 auto;
  height: 68px;
  width: 48px;
}
</style>
