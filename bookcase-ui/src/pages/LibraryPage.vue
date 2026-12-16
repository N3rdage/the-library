<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { useDisplay } from 'vuetify';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import {
  bookCountLabel,
  booksRequest,
  categories,
  drillQuery,
  genreItems,
  groupings,
  groupsRequest,
  isGrouped,
  optionItems,
  queryFromState,
  sameFilters,
  sameState,
  showingLine,
  stateFromQuery,
  statuses,
  subtitleLine,
  type LibraryListState,
} from './libraryList';
import LibraryStatusMenu from './LibraryStatusMenu.vue';
import MarkReadDialog from './MarkReadDialog.vue';
import BookCover from './BookCover.vue';
import { problemText } from '../api/problemText';
import { mdiChevronDown, mdiChevronRight, mdiChevronUp, mdiMagnify } from '../theme/icons';

type BookListItem = components['schemas']['BookListItem'];
type GroupRow = components['schemas']['GroupRow'];
type BookStatus = components['schemas']['BookStatus'];
type FilterOptions = components['schemas']['LibraryFilterOptions'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; books: BookListItem[]; totalCount: number; totalPages: number; page: number }
  | { status: 'grouped'; groups: GroupRow[] }
  | { status: 'failed'; message: string };

const route = useRoute();
const router = useRouter();
const { mdAndUp } = useDisplay();

// The URL holds the search, the filters and the page; the search box is a draft of q.
const current = computed(() => stateFromQuery(route.query));
const draft = ref(current.value.q);
const state = ref<LoadState>({ status: 'loading' });
// The filter dropdowns' contents; empty if they could not be loaded, and the list still works.
const options = ref<FilterOptions>({ genres: [], tags: [], series: [], authors: [] });
const showFilters = ref(false);
const genres = computed(() => genreItems(options.value.genres));
const tags = computed(() => optionItems(options.value.tags));
const series = computed(() => optionItems(options.value.series, '(no series)'));

// Counts loads, so a slow answer to an earlier URL cannot replace a later one.
let loads = 0;

async function load() {
  const run = ++loads;
  const requested = current.value;
  const { page } = requested;
  actionError.value = '';
  state.value = { status: 'loading' };
  try {
    const client = props.client ?? getApiClient();
    if (isGrouped(requested)) {
      const { data, response } = await client.GET('/api/library/groups', { params: { query: groupsRequest(requested) } });
      if (run !== loads) return;
      state.value = data
        ? { status: 'grouped', groups: data }
        : { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    const { data, response } = await client.GET('/api/library/books', {
      params: { query: booksRequest(requested) },
    });
    if (run !== loads) return;
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    const served = Number(data.page);
    state.value = { status: 'ready', books: data.books, totalCount: Number(data.totalCount), totalPages: Number(data.totalPages), page: served };
    if (served !== page) await router.replace({ query: queryFromState({ ...requested, page: served }) });
  } catch {
    if (run === loads) state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

// A change of search or filter replaces the URL and starts again at page 1. The
// fields also announce values they already hold (on mount, for one); those change nothing.
function change(patch: Partial<LibraryListState>) {
  const next = { ...current.value, ...patch };
  if (!sameFilters(next, current.value)) void router.replace({ query: queryFromState({ ...next, page: 1 }) });
}

// Enter commits the draft as the search. On an unchanged search on page 1 the
// URL stays as it is, so the list is reloaded directly.
function search() {
  const q = draft.value.trim();
  if (q !== current.value.q) change({ q });
  else if (current.value.page === 1) void load();
  else goToPage(1);
}

function clearFilters() {
  draft.value = '';
  void router.replace({ query: {} });
}

function goToPage(page: number) {
  void router.replace({ query: queryFromState({ ...current.value, page }) });
}

// A pushed navigation, so Back returns to the grouped view.
function drill(row: GroupRow) {
  void router.push({ query: drillQuery(current.value, row) });
}

const empty = computed(() => {
  const shown = state.value;
  if (shown.status === 'ready') return !shown.books.length;
  return shown.status === 'grouped' && !shown.groups.length;
});

// A page the server clamped to is already on screen by the time it reaches the URL.
function alreadyShown(next: LibraryListState) {
  return state.value.status === 'ready' && state.value.page === next.page;
}

watch(current, (next, previous) => {
  if (next.q !== previous.q) draft.value = next.q;
  if (sameState(next, previous)) return;
  if (!(sameFilters(next, previous) && alreadyShown(next))) void load();
});

const actionError = ref('');
// The book the Mark as read dialog is open for.
const markReading = ref<BookListItem | null>(null);

// Runs one inline action; a refusal or a network failure shows its message above
// the rows and answers false. A success leaves the rows to the caller to patch.
async function act(what: string, run: (client: ApiClient) => Promise<{ response: Response; error?: unknown }>) {
  actionError.value = '';
  try {
    const { response, error } = await run(props.client ?? getApiClient());
    if (response.ok) return true;
    actionError.value = (response.status === 404 && 'That book no longer exists.')
      || problemText(error)
      || `Could not save the ${what}. The server answered ${response.status}.`;
  } catch {
    actionError.value = `Could not save the ${what}. Check your connection and try again.`;
  }
  return false;
}

// Edited rows are patched in place rather than reloaded, so a book that no longer
// matches the status filter stays on screen until the next load.
async function setStatus(book: BookListItem, status: BookStatus) {
  if (status === book.status) return;
  if (status === 'Read') {
    actionError.value = '';
    markReading.value = book;
    return;
  }
  const ok = await act('status', (client) =>
    client.PUT('/api/books/{bookId}/status', { params: { path: { bookId: Number(book.id) } }, body: { status } }));
  if (ok) book.status = status;
}

async function setRating(book: BookListItem, value: string | number) {
  const rating = Number(value);
  const ok = await act('rating', (client) =>
    client.PUT('/api/books/{bookId}/rating', { params: { path: { bookId: Number(book.id) } }, body: { rating } }));
  if (ok) book.rating = rating;
}

async function markRead(rating: number, notes: string) {
  const book = markReading.value;
  if (!book) return;
  markReading.value = null;
  const ok = await act('book', (client) =>
    client.PUT('/api/books/{bookId}/mark-read', { params: { path: { bookId: Number(book.id) } }, body: { rating, notes: notes.trim() ? notes : null } }));
  if (ok) {
    book.status = 'Read';
    book.rating = rating;
  }
}

async function loadOptions() {
  try {
    const { data } = await (props.client ?? getApiClient()).GET('/api/library/filter-options');
    if (data) options.value = data;
  } catch {
    // The dropdowns stay empty; the list does not need them.
  }
}

onMounted(() => {
  void load();
  void loadOptions();
});
</script>

<template>
  <v-container class="library">
    <h1 class="bc-page-title">
      Library
    </h1>

    <!-- The filters sit in a panel, as Blazor's MudPaper. On a phone, Filters and
         Clear filters share the row under the search box. -->
    <v-card
      class="library__filters"
      data-test="filters-panel"
    >
      <v-row density="compact">
        <v-col
          cols="12"
          md="3"
        >
          <v-text-field
            v-model="draft"
            label="Search"
            placeholder="Title or author..."
            persistent-placeholder
            :prepend-inner-icon="mdiMagnify"
            hide-details
            data-test="search"
            @keydown.enter="search"
          />
        </v-col>
        <template v-if="!mdAndUp">
          <v-col cols="6">
            <v-btn
              variant="outlined"
              block
              :append-icon="showFilters ? mdiChevronUp : mdiChevronDown"
              data-test="toggle-filters"
              @click="showFilters = !showFilters"
            >
              Filters
            </v-btn>
          </v-col>
          <v-col cols="6">
            <v-btn
              variant="outlined"
              block
              data-test="clear-filters"
              @click="clearFilters"
            >
              Clear filters
            </v-btn>
          </v-col>
        </template>
        <template v-if="mdAndUp || showFilters">
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.group"
              :items="[...groupings]"
              label="Group by"
              hide-details
              data-test="group-by"
              @update:model-value="change({ group: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.category"
              :items="[...categories]"
              label="Category"
              hide-details
              data-test="category"
              @update:model-value="change({ category: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.genre"
              :items="genres"
              label="Genre"
              hide-details
              data-test="genre-filter"
              @update:model-value="change({ genre: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.tag"
              :items="tags"
              label="Tag"
              hide-details
              data-test="tag-filter"
              @update:model-value="change({ tag: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.series"
              :items="series"
              label="Series"
              hide-details
              data-test="series-filter"
              @update:model-value="change({ series: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              :model-value="current.status"
              :items="[...statuses]"
              label="Status"
              hide-details
              data-test="status-filter"
              @update:model-value="change({ status: $event })"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-switch
              :model-value="current.removed"
              label="Removed"
              hide-details
              data-test="removed-filter"
              @update:model-value="change({ removed: $event === true })"
            />
          </v-col>
          <v-col
            cols="12"
            md="3"
          >
            <!-- The filter matches an author name exactly, so it commits only on a
               picked suggestion or a clear; typed text that is not picked reverts. -->
            <v-autocomplete
              :model-value="current.author || null"
              :items="options.authors"
              label="Author"
              clearable
              hide-details
              data-test="author-filter"
              @update:model-value="change($event ? { author: $event, various: false } : { author: '' })"
            />
          </v-col>
        </template>
        <v-col
          v-if="current.various"
          cols="auto"
        >
          <v-chip
            closable
            data-test="various-chip"
            @click:close="change({ various: false })"
          >
            Various authors
          </v-chip>
        </v-col>
        <v-col
          v-if="mdAndUp"
          md="auto"
        >
          <v-btn
            variant="outlined"
            data-test="clear-filters"
            @click="clearFilters"
          >
            Clear filters
          </v-btn>
        </v-col>
      </v-row>
    </v-card>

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
      v-else-if="empty"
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

    <!-- Panel rows with dividers, a count pill and a chevron, as Blazor's group rows. -->
    <v-card
      v-else-if="state.status === 'grouped'"
      data-test="groups"
    >
      <v-list class="py-0">
        <v-list-item
          v-for="item in state.groups"
          :key="item.key"
          class="library__group"
          data-test="group-row"
          @click="drill(item)"
        >
          <v-list-item-title class="library__title">
            {{ item.label }}
          </v-list-item-title>
          <template #append>
            <v-chip
              size="small"
              variant="outlined"
              class="mr-2"
              data-test="group-count"
            >
              {{ bookCountLabel(item.count) }}
            </v-chip>
            <v-icon
              :icon="mdiChevronRight"
              size="small"
              color="secondary"
            />
          </template>
        </v-list-item>
      </v-list>
    </v-card>
    <template v-else>
      <v-alert
        v-if="actionError"
        type="error"
        class="mb-4"
        data-test="action-error"
      >
        {{ actionError }}
      </v-alert>
      <mark-read-dialog
        :open="markReading !== null"
        :title="markReading?.title ?? ''"
        :initial-rating="Number(markReading?.rating ?? 0)"
        @save="markRead"
        @cancel="markReading = null"
      />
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
                <book-cover
                  :src="book.coverUrl"
                  :width="40"
                  :height="56"
                />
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
              <library-status-menu
                :status="book.status"
                @pick="setStatus(book, $event)"
              />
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
                density="compact"
                size="small"
                color="secondary"
                clearable
                data-test="rating"
                @update:model-value="setRating(book, $event)"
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
            <book-cover
              :src="book.coverUrl"
              :width="40"
              :height="56"
            />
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
              <library-status-menu
                :status="book.status"
                @pick="setStatus(book, $event)"
              />
              <v-rating
                :model-value="Number(book.rating)"
                density="compact"
                size="small"
                color="secondary"
                clearable
                data-test="rating"
                @update:model-value="setRating(book, $event)"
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
  max-width: var(--bc-page-width);
  padding: var(--bc-space-20);
}

.library__filters {
  margin-bottom: var(--bc-space-16);
  padding: var(--bc-space-12);
}

.library__group + .library__group {
  border-top: 1px solid rgba(var(--v-border-color), var(--v-border-opacity));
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
  width: var(--bc-cover-column);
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
