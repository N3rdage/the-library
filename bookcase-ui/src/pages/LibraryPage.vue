<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { useDisplay } from 'vuetify';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { queryFromState, showingLine, stateFromQuery, subtitleLine } from './libraryList';

type BookListItem = components['schemas']['BookListItem'];
type BookStatus = components['schemas']['BookStatus'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; books: BookListItem[]; totalCount: number; totalPages: number; page: number }
  | { status: 'failed'; message: string };

const route = useRoute();
const router = useRouter();
const { mdAndUp } = useDisplay();

// The URL holds q and page and nothing else; the search box is a draft of q.
const current = computed(() => stateFromQuery(route.query));
const draft = ref(current.value.q);
const state = ref<LoadState>({ status: 'loading' });

const statusColors: Record<BookStatus, string> = {
  Unread: 'default',
  Reading: 'primary',
  Read: 'success',
  Reference: 'tertiary',
};

// Counts loads, so a slow answer to an earlier URL cannot replace a later one.
let loads = 0;

async function load() {
  const run = ++loads;
  const { q, page } = current.value;
  state.value = { status: 'loading' };
  try {
    const client = props.client ?? getApiClient();
    const { data, response } = await client.GET('/api/library/books', {
      params: { query: { ...(q ? { q } : {}), page } },
    });
    if (run !== loads) return;
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    const served = Number(data.page);
    state.value = { status: 'ready', books: data.books, totalCount: Number(data.totalCount), totalPages: Number(data.totalPages), page: served };
    if (served !== page) await router.replace({ query: queryFromState({ q, page: served }) });
  } catch {
    if (run === loads) state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

// Enter commits the draft as the search, starting again at page 1.
function search() {
  void router.replace({ query: queryFromState({ q: draft.value.trim(), page: 1 }) });
}

function goToPage(page: number) {
  void router.replace({ query: queryFromState({ q: current.value.q, page }) });
}

// A page the server clamped to is already on screen by the time it reaches the URL.
function alreadyShown(next: { q: string; page: number }, previous: { q: string }) {
  return next.q === previous.q && state.value.status === 'ready' && state.value.page === next.page;
}

watch(current, (next, previous) => {
  if (next.q !== previous.q) draft.value = next.q;
  if ((next.q !== previous.q || next.page !== previous.page) && !alreadyShown(next, previous)) void load();
});

onMounted(load);
</script>

<template>
  <v-container class="library">
    <h1 class="bc-page-title">
      Library
    </h1>

    <v-text-field
      v-model="draft"
      label="Search"
      placeholder="Title or author..."
      hide-details
      class="library__search"
      data-test="search"
      @keydown.enter="search"
    />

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

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <div
      v-else-if="!state.books.length"
      class="library__empty"
      data-test="empty"
    >
      <p>No books found.</p>
      <v-btn
        color="primary"
        size="small"
        :to="{ name: 'add' }"
        data-test="add-first"
      >
        Add your first book
      </v-btn>
    </div>

    <template v-else>
      <table
        v-if="mdAndUp"
        class="library__table"
        data-test="table"
      >
        <thead>
          <tr>
            <th class="library__cover-column" />
            <th>Title</th>
            <th>Author</th>
            <th>Genres</th>
            <th>Tags</th>
            <th>Status</th>
            <th>Rating</th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="book in state.books"
            :key="book.id"
            data-test="row"
          >
            <td>
              <router-link
                :to="{ name: 'book-detail', params: { id: String(book.id) } }"
                :aria-label="`Open ${book.title}`"
                data-test="cover-link"
              >
                <img
                  v-if="book.coverUrl"
                  :src="book.coverUrl"
                  alt=""
                  loading="lazy"
                  decoding="async"
                  class="library__cover"
                >
                <span
                  v-else
                  class="library__cover library__cover--none"
                >--</span>
              </router-link>
            </td>
            <td>
              <div
                class="library__title"
                data-test="title"
              >
                {{ book.title }}
              </div>
              <div
                v-if="subtitleLine(book.subtitle, book.workCount)"
                class="library__secondary"
                data-test="subtitle"
              >
                {{ subtitleLine(book.subtitle, book.workCount) }}
              </div>
            </td>
            <td data-test="author">
              {{ book.author }}
            </td>
            <td>
              <v-chip
                v-for="genre in book.genres"
                :key="genre"
                size="small"
                variant="outlined"
                class="library__chip"
                data-test="genre"
              >
                {{ genre }}
              </v-chip>
            </td>
            <td>
              <v-chip
                v-for="tag in book.tags"
                :key="tag"
                size="small"
                color="info"
                class="library__chip"
                data-test="tag"
              >
                {{ tag }}
              </v-chip>
            </td>
            <td>
              <v-chip
                size="small"
                :color="statusColors[book.status]"
                data-test="status"
              >
                {{ book.status }}
              </v-chip>
              <v-chip
                v-if="book.lentTo"
                size="small"
                variant="outlined"
                color="warning"
                class="library__chip"
                data-test="lent"
              >
                Lent to {{ book.lentTo }}
              </v-chip>
              <v-chip
                v-if="book.removed"
                size="small"
                variant="outlined"
                class="library__chip"
                data-test="removed"
              >
                {{ book.removed }}
              </v-chip>
            </td>
            <td>
              <v-rating
                :model-value="Number(book.rating)"
                readonly
                density="compact"
                size="small"
                color="secondary"
                data-test="rating"
              />
            </td>
          </tr>
        </tbody>
      </table>

      <div
        v-else
        data-test="cards"
      >
        <div
          v-for="book in state.books"
          :key="book.id"
          class="library__card"
          data-test="row"
        >
          <router-link
            :to="{ name: 'book-detail', params: { id: String(book.id) } }"
            :aria-label="`Open ${book.title}`"
            data-test="cover-link"
          >
            <img
              v-if="book.coverUrl"
              :src="book.coverUrl"
              alt=""
              loading="lazy"
              decoding="async"
              class="library__cover"
            >
            <span
              v-else
              class="library__cover library__cover--none"
            >--</span>
          </router-link>
          <div class="library__card-body">
            <div
              class="library__title"
              data-test="title"
            >
              {{ book.title }}
            </div>
            <div
              class="library__secondary"
              data-test="author"
            >
              {{ book.author }}
            </div>
            <div
              v-if="subtitleLine(book.subtitle, book.workCount)"
              class="library__secondary"
              data-test="subtitle"
            >
              {{ subtitleLine(book.subtitle, book.workCount) }}
            </div>
            <div class="library__chips">
              <v-chip
                v-for="genre in book.genres"
                :key="genre"
                size="small"
                variant="outlined"
                data-test="genre"
              >
                {{ genre }}
              </v-chip>
              <v-chip
                v-for="tag in book.tags"
                :key="tag"
                size="small"
                color="info"
                data-test="tag"
              >
                {{ tag }}
              </v-chip>
            </div>
            <div class="library__chips">
              <v-chip
                size="small"
                :color="statusColors[book.status]"
                data-test="status"
              >
                {{ book.status }}
              </v-chip>
              <v-rating
                :model-value="Number(book.rating)"
                readonly
                density="compact"
                size="small"
                color="secondary"
                data-test="rating"
              />
              <v-chip
                v-if="book.lentTo"
                size="small"
                variant="outlined"
                color="warning"
                data-test="lent"
              >
                Lent to {{ book.lentTo }}
              </v-chip>
              <v-chip
                v-if="book.removed"
                size="small"
                variant="outlined"
                data-test="removed"
              >
                {{ book.removed }}
              </v-chip>
            </div>
          </div>
        </div>
      </div>

      <div
        v-if="state.totalPages > 1"
        class="library__pager"
        data-test="pager"
      >
        <v-btn
          variant="outlined"
          :disabled="state.page <= 1"
          data-test="previous"
          @click="goToPage(state.page - 1)"
        >
          Previous
        </v-btn>
        <span data-test="page-of">Page {{ state.page }} of {{ state.totalPages }}</span>
        <v-btn
          variant="outlined"
          :disabled="state.page >= state.totalPages"
          data-test="next"
          @click="goToPage(state.page + 1)"
        >
          Next
        </v-btn>
      </div>
      <p
        class="library__secondary library__showing"
        data-test="showing"
      >
        {{ showingLine(state.page, state.totalCount) }}
      </p>
    </template>
  </v-container>
</template>

<style scoped>
.library {
  max-width: 1280px;
  padding: var(--bc-space-20);
}

.library__search {
  margin-bottom: var(--bc-space-16);
}

.library__empty {
  align-items: center;
  color: var(--bc-color-faded-ink);
  display: flex;
  flex-direction: column;
  gap: var(--bc-space-8);
  padding: var(--bc-space-24);
}

.library__table {
  border-collapse: collapse;
  width: 100%;
}

.library__table th {
  color: var(--bc-color-faded-ink);
  font-weight: 500;
  padding: var(--bc-space-8);
  text-align: left;
}

.library__table td {
  border-top: 1px solid var(--bc-color-aged-parchment);
  padding: var(--bc-space-8);
  vertical-align: top;
}

.library__cover-column {
  width: 60px;
}

.library__cover {
  border-radius: var(--bc-radius);
  display: block;
  height: 56px;
  object-fit: cover;
  width: 40px;
}

.library__cover--none {
  align-items: center;
  background: var(--bc-color-aged-parchment);
  color: var(--bc-color-faded-ink);
  display: flex;
  justify-content: center;
}

.library__title {
  font-weight: 500;
}

.library__secondary {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
}

.library__chip {
  margin: 0 var(--bc-space-4) var(--bc-space-4) 0;
}

.library__card {
  display: flex;
  gap: var(--bc-space-12);
  padding: var(--bc-space-12) 0;
  border-bottom: 1px solid var(--bc-color-aged-parchment);
}

.library__card-body {
  flex: 1;
  min-width: 0;
}

.library__chips {
  align-items: center;
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-4);
  margin-top: var(--bc-space-4);
}

.library__pager {
  align-items: center;
  display: flex;
  gap: var(--bc-space-16);
  justify-content: center;
  margin-top: var(--bc-space-16);
}

.library__showing {
  margin-top: var(--bc-space-8);
  text-align: center;
}
</style>
