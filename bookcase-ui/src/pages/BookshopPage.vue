<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue';
import {
  findBookByIsbn,
  findBooksByAuthor,
  getSeriesGaps,
  searchAuthors,
  searchBooksByTitle,
  type AuthorSnapshot,
  type BookSnapshot,
  type IsbnMatch,
} from '../catalog/catalogStore';
import type { SeriesGap } from '../catalog/seriesGaps';
import { authorLine, editionLine, isLookupIsbn, normaliseIsbnInput, seriesLine } from '../catalog/isbnLookup';
import IsbnScanDialog from '../scan/IsbnScanDialog.vue';
import { useCatalogStore } from '../stores/catalog';

const catalog = useCatalogStore();
catalog.watchConnectivity();

const lastSynced = computed(() => {
  const syncedAt = catalog.meta?.syncedAt;
  return syncedAt ? new Date(syncedAt).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' }) : undefined;
});

type Answer =
  | { kind: 'found'; isbn: string; match: IsbnMatch }
  | { kind: 'missing'; isbn: string }
  | { kind: 'problem'; message: string };

const typed = ref('');
const scanning = ref(false);
const answer = ref<Answer | undefined>(undefined);

async function lookUp(raw: string) {
  const isbn = normaliseIsbnInput(raw);
  if (!isLookupIsbn(isbn)) {
    answer.value = { kind: 'problem', message: 'Enter a 10- or 13-digit ISBN.' };
    return;
  }
  try {
    const match = await findBookByIsbn(isbn);
    answer.value = match ? { kind: 'found', isbn, match } : { kind: 'missing', isbn };
  } catch (failure) {
    answer.value = { kind: 'problem', message: `Lookup failed: ${failure instanceof Error ? failure.message : String(failure)}` };
  }
}

async function scanned(isbn: string) {
  scanning.value = false;
  typed.value = isbn;
  await lookUp(isbn);
}

type Mode = 'isbn' | 'author' | 'title' | 'gaps';

const mode = ref<Mode>('isbn');
const searchText = ref('');
const authorHits = ref<AuthorSnapshot[]>([]);
const pickedAuthor = ref<AuthorSnapshot | undefined>(undefined);
const bookHits = ref<BookSnapshot[]>([]);
const gaps = ref<SeriesGap[] | undefined>(undefined);
const searchProblem = ref<string | undefined>(undefined);
let searchRun = 0;

async function runSearch() {
  const run = ++searchRun;
  pickedAuthor.value = undefined;
  searchProblem.value = undefined;
  try {
    if (mode.value === 'author') {
      const found = await searchAuthors(searchText.value);
      if (run === searchRun) {
        authorHits.value = found;
        bookHits.value = [];
      }
    } else if (mode.value === 'title') {
      const found = await searchBooksByTitle(searchText.value);
      if (run === searchRun) bookHits.value = found;
    } else if (mode.value === 'gaps') {
      const found = await getSeriesGaps();
      if (run === searchRun) gaps.value = found;
    }
  } catch (failure) {
    if (run === searchRun) searchProblem.value = `Search failed: ${failure instanceof Error ? failure.message : String(failure)}`;
  }
}

async function pickAuthor(author: AuthorSnapshot) {
  const run = ++searchRun;
  try {
    const books = await findBooksByAuthor(Number(author.id));
    if (run !== searchRun) return;
    pickedAuthor.value = author;
    bookHits.value = books;
  } catch (failure) {
    if (run === searchRun) searchProblem.value = `Search failed: ${failure instanceof Error ? failure.message : String(failure)}`;
  }
}

watch([mode, searchText], () => {
  authorHits.value = [];
  bookHits.value = [];
  gaps.value = undefined;
  void runSearch();
});

// A refresh changes the saved catalogue, so the gaps on screen are reloaded.
watch(
  () => catalog.meta,
  () => {
    if (mode.value === 'gaps') void runSearch();
  },
);

onMounted(async () => {
  await catalog.loadCached();
  if (catalog.online) await catalog.refresh();
});
</script>

<template>
  <v-container class="bookshop">
    <h1 class="bc-page-title">
      Bookshop
    </h1>

    <v-alert
      v-if="!catalog.online"
      type="info"
      class="bookshop__note"
      data-test="offline-note"
    >
      Offline: showing the catalogue saved on this device
    </v-alert>

    <v-alert
      v-if="catalog.error"
      type="error"
      class="bookshop__note"
      data-test="refresh-error"
    >
      {{ catalog.error }}
    </v-alert>

    <v-card class="bookshop__card">
      <v-card-text>
        <template v-if="catalog.meta">
          <p data-test="book-count">
            <strong>{{ catalog.meta.bookCount }}</strong> books saved on this device
          </p>
          <p data-test="last-synced">
            Last synced {{ lastSynced }}
          </p>
        </template>
        <p
          v-else-if="catalog.loaded"
          data-test="empty"
        >
          {{ catalog.online ? 'No catalogue is saved on this device yet.' : 'No catalogue is saved on this device yet, and you are offline.' }}
        </p>
        <v-btn
          variant="outlined"
          size="small"
          class="bookshop__refresh"
          :disabled="catalog.refreshing || !catalog.online"
          :loading="catalog.refreshing"
          data-test="refresh"
          @click="catalog.refresh()"
        >
          Refresh
        </v-btn>
      </v-card-text>
    </v-card>

    <v-card
      v-if="catalog.meta"
      class="bookshop__card"
    >
      <v-card-text>
        <v-btn-toggle
          v-model="mode"
          mandatory
          divided
          color="primary"
          class="bookshop__modes"
        >
          <v-btn
            value="isbn"
            data-test="mode-isbn"
          >
            ISBN
          </v-btn>
          <v-btn
            value="author"
            data-test="mode-author"
          >
            Author
          </v-btn>
          <v-btn
            value="title"
            data-test="mode-title"
          >
            Title
          </v-btn>
          <v-btn
            value="gaps"
            data-test="mode-gaps"
          >
            Gaps
          </v-btn>
        </v-btn-toggle>
        <template v-if="mode === 'isbn'">
          <v-text-field
            v-model="typed"
            label="ISBN"
            hint="10 or 13 digits"
            inputmode="numeric"
            data-test="isbn"
            @keydown.enter="lookUp(typed)"
          />
          <div class="bookshop__actions">
            <v-btn
              color="primary"
              aria-label="Scan an ISBN barcode"
              data-test="scan"
              @click="scanning = true"
            >
              Scan
            </v-btn>
            <v-btn
              color="primary"
              variant="outlined"
              aria-label="Look up this ISBN in the saved catalogue"
              data-test="look-up"
              @click="lookUp(typed)"
            >
              Look up
            </v-btn>
          </div>
        </template>
        <v-text-field
          v-else-if="mode !== 'gaps'"
          v-model="searchText"
          :label="mode === 'author' ? 'Author name' : 'Title'"
          data-test="search"
        />
      </v-card-text>
    </v-card>

    <v-alert
      v-if="searchProblem"
      type="warning"
      class="bookshop__note"
      data-test="search-problem"
    >
      {{ searchProblem }}
    </v-alert>

    <v-card
      v-if="mode === 'author' && authorHits.length && !pickedAuthor"
      class="bookshop__card"
    >
      <v-list data-test="author-hits">
        <v-list-item
          v-for="author in authorHits"
          :key="author.id"
          :title="author.name"
          :subtitle="author.bookCount === 1 ? '1 book' : `${author.bookCount} books`"
          data-test="author-hit"
          @click="pickAuthor(author)"
        />
      </v-list>
    </v-card>

    <v-card
      v-if="(mode === 'author' || mode === 'title') && (bookHits.length || pickedAuthor)"
      class="bookshop__card"
    >
      <v-card-title
        v-if="pickedAuthor"
        data-test="picked-author"
      >
        {{ pickedAuthor.name }}
      </v-card-title>
      <v-list data-test="book-hits">
        <v-list-item
          v-for="book in bookHits"
          :key="book.id"
          :title="book.title || '(untitled)'"
          :subtitle="authorLine(book)"
          :to="{ name: 'book-detail', params: { id: String(book.id) } }"
          data-test="book-hit"
        >
          <template
            v-if="book.status"
            #append
          >
            <v-chip
              size="small"
              data-test="book-status"
            >
              {{ book.status }}
            </v-chip>
          </template>
        </v-list-item>
      </v-list>
    </v-card>

    <v-alert
      v-else-if="(mode === 'author' || mode === 'title') && searchText.trim() && !authorHits.length && !searchProblem"
      type="info"
      class="bookshop__note"
      data-test="no-matches"
    >
      Nothing in your collection matches.
    </v-alert>

    <v-card
      v-if="mode === 'gaps' && gaps?.length"
      class="bookshop__card"
    >
      <v-list data-test="gaps">
        <v-list-item
          v-for="gap in gaps"
          :key="gap.seriesId"
          :title="gap.seriesName"
          :subtitle="`${gap.ownedCount} of ${gap.expectedCount} owned`"
          data-test="gap-series"
        >
          <div class="bookshop__missing">
            <v-chip
              v-for="order in gap.missingOrders"
              :key="order"
              size="small"
              data-test="gap-missing"
            >
              #{{ order }}
            </v-chip>
          </div>
        </v-list-item>
      </v-list>
    </v-card>

    <v-alert
      v-else-if="mode === 'gaps' && gaps && !searchProblem"
      type="info"
      class="bookshop__note"
      data-test="no-gaps"
    >
      No gaps in series with a known length.
    </v-alert>

    <v-alert
      v-if="mode === 'isbn' && answer?.kind === 'problem'"
      type="warning"
      class="bookshop__note"
      data-test="lookup-problem"
    >
      {{ answer.message }}
    </v-alert>

    <v-card
      v-else-if="mode === 'isbn' && answer?.kind === 'missing'"
      class="bookshop__card"
      data-test="not-found"
    >
      <v-card-text>
        <v-chip
          size="small"
          data-test="missing-label"
        >
          Not in your library
        </v-chip>
        <p class="bookshop__isbn">
          ISBN {{ answer.isbn }}
        </p>
        <p
          v-if="!catalog.online"
          data-test="missing-offline"
        >
          Adding needs a connection.
        </p>
      </v-card-text>
      <v-card-actions>
        <v-btn
          color="primary"
          :disabled="!catalog.online"
          :to="{ name: 'add', query: { isbn: answer.isbn } }"
          data-test="missing-add"
        >
          Add to library
        </v-btn>
        <v-btn
          color="primary"
          variant="outlined"
          :disabled="!catalog.online"
          :to="{ name: 'wishlist', query: { isbn: answer.isbn } }"
          data-test="missing-wishlist"
        >
          Add to wishlist
        </v-btn>
      </v-card-actions>
    </v-card>

    <v-card
      v-else-if="mode === 'isbn' && answer?.kind === 'found'"
      class="bookshop__card"
      data-test="found"
    >
      <v-card-title data-test="found-title">
        {{ answer.match.book.title || '(untitled)' }}
      </v-card-title>
      <v-card-text>
        <p data-test="found-author">
          {{ authorLine(answer.match.book) }}
        </p>
        <p
          v-if="seriesLine(answer.match.book, answer.match.seriesName)"
          data-test="found-series"
        >
          {{ seriesLine(answer.match.book, answer.match.seriesName) }}
        </p>
        <ul
          v-if="answer.match.book.editions?.length"
          data-test="found-editions"
        >
          <li
            v-for="edition in answer.match.book.editions"
            :key="edition.id"
          >
            {{ editionLine(edition) }}
          </li>
        </ul>
        <v-chip
          v-if="answer.match.book.status"
          size="small"
          data-test="found-status"
        >
          {{ answer.match.book.status }}
        </v-chip>
        <p>ISBN {{ answer.isbn }}</p>
      </v-card-text>
      <v-card-actions>
        <v-btn
          color="primary"
          variant="outlined"
          :to="{ name: 'book-detail', params: { id: String(answer.match.book.id) } }"
          data-test="found-view"
        >
          View book
        </v-btn>
      </v-card-actions>
    </v-card>

    <isbn-scan-dialog
      v-if="scanning"
      @isbn="scanned"
      @close="scanning = false"
    />
  </v-container>
</template>

<style scoped>
.bookshop {
  max-width: 960px;
  padding: var(--bc-space-20);
}

.bookshop__actions {
  display: flex;
  gap: var(--bc-space-8);
}

.bookshop__missing {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
  margin-top: var(--bc-space-8);
}

.bookshop__isbn {
  margin-top: var(--bc-space-8);
}

.bookshop__modes {
  margin-bottom: var(--bc-space-16);
}
.bookshop__refresh {
  margin-top: var(--bc-space-8);
}

.bookshop__note,
.bookshop__card {
  margin-bottom: var(--bc-space-16);
}
</style>
