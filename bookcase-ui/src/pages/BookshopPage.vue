<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { findBookByIsbn, type IsbnMatch } from '../catalog/catalogStore';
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
      </v-card-text>
    </v-card>

    <v-card
      v-if="catalog.meta"
      class="bookshop__card"
    >
      <v-card-text>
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
      </v-card-text>
    </v-card>

    <v-alert
      v-if="answer?.kind === 'problem'"
      type="warning"
      class="bookshop__note"
      data-test="lookup-problem"
    >
      {{ answer.message }}
    </v-alert>

    <v-card
      v-else-if="answer?.kind === 'missing'"
      class="bookshop__card"
      data-test="not-found"
    >
      <v-card-text>
        ISBN {{ answer.isbn }} isn't in your collection.
      </v-card-text>
    </v-card>

    <v-card
      v-else-if="answer?.kind === 'found'"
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
        <p>ISBN {{ answer.isbn }}</p>
      </v-card-text>
    </v-card>

    <v-btn
      color="primary"
      size="large"
      block
      :disabled="catalog.refreshing || !catalog.online"
      :loading="catalog.refreshing"
      data-test="refresh"
      @click="catalog.refresh()"
    >
      Refresh
    </v-btn>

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

.bookshop__note,
.bookshop__card {
  margin-bottom: var(--bc-space-16);
}
</style>
