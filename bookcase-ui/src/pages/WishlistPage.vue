<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useRoute, useRouter } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import WishlistGapsCard from './WishlistGapsCard.vue';
import WishlistSearchCard from './WishlistSearchCard.vue';
import { problemText } from '../api/problemText';

type WishlistRow = components['schemas']['WishlistRow'];
type Priority = components['schemas']['WishlistPriority'];
type Candidate = components['schemas']['WishlistCandidateResponse'];
type AddedItem = components['schemas']['WishlistItemResult'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();
const router = useRouter();
const route = useRoute();

const priorities: Priority[] = ['High', 'Medium', 'Low'];
const priorityColors: Record<Priority, string> = { High: 'error', Medium: 'warning', Low: 'secondary' };

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const rows = ref<WishlistRow[]>([]);
const error = ref('');
const notice = ref('');

// An ISBN in the address (from the Bookshop page) opens the form with it filled in.
const queryIsbn = typeof route.query.isbn === 'string' ? route.query.isbn : '';
const showQuickAdd = ref(queryIsbn !== '');
const title = ref('');
const author = ref('');
const isbn = ref(queryIsbn);
const priority = ref<Priority>('Medium');

// The server's order: High first, then by title.
function sortRows(list: WishlistRow[]) {
  return [...list].sort(
    (a, b) => priorities.indexOf(a.priority) - priorities.indexOf(b.priority) || a.title.localeCompare(b.title),
  );
}

async function load(quiet = false) {
  if (!quiet) state.value = { status: 'loading' };
  try {
    const { data, response } = await (props.client ?? getApiClient()).GET('/api/wishlist');
    if (!data) {
      if (quiet) return;
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    rows.value = data;
    state.value = { status: 'ready' };
  } catch {
    if (quiet) return;
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

// Runs one action; a refusal or a network failure shows its message above the page.
async function act<T>(
  what: string,
  run: (client: ApiClient) => Promise<{ data?: T; response: Response; error?: unknown }>,
  onGone?: () => void,
) {
  error.value = '';
  notice.value = '';
  try {
    const result = await run(props.client ?? getApiClient());
    if (result.response.ok) return result;
    if (result.response.status === 404) onGone?.();
    error.value = (result.response.status === 404 && 'That item is no longer on your wishlist.')
      || problemText(result.error)
      || `Could not ${what}. The server answered ${result.response.status}.`;
  } catch {
    error.value = `Could not ${what}. Check your connection and try again.`;
  }
  return undefined;
}

function insert(added: AddedItem) {
  rows.value = sortRows([
    ...rows.value,
    { ...added, isbn: added.primaryIsbn, seriesName: null, seriesOrder: null },
  ]);
}

async function addCandidate(candidate: Candidate) {
  const result = await act('add the book', (client) =>
    client.POST('/api/wishlist', {
      body: {
        title: candidate.title ?? '',
        author: candidate.author,
        priority: 'Medium',
        isbns: candidate.isbns,
        coverUrl: candidate.coverUrl,
      },
    }));
  const added = result?.data;
  if (!added) return;
  insert(added);
  notice.value = `Added ${added.title} to your wishlist.`;
}

async function add() {
  const name = title.value.trim();
  if (!name) return;
  const isbnText = isbn.value.trim();
  const result = await act('add the book', (client) =>
    client.POST('/api/wishlist', {
      body: {
        title: name,
        author: author.value.trim() || null,
        priority: priority.value,
        isbns: isbnText ? [isbnText] : null,
        coverUrl: null,
      },
    }));
  const added = result?.data;
  if (!added) return;
  insert(added);
  title.value = '';
  author.value = '';
  isbn.value = '';
  priority.value = 'Medium';
  showQuickAdd.value = false;
  notice.value = `Added ${added.title} to your wishlist.`;
}

async function bought(row: WishlistRow) {
  const result = await act('mark the book as bought', (client) =>
    client.POST('/api/wishlist/{itemId}/bought', { params: { path: { itemId: Number(row.id) } } }),
    () => { rows.value = rows.value.filter((r) => r.id !== row.id); });
  if (!result?.data) return;
  rows.value = rows.value.filter((r) => r.id !== row.id);
  await router.push({ name: 'book-detail', params: { id: String(result.data.bookId) } });
}

async function remove(row: WishlistRow) {
  const result = await act('remove the book', (client) =>
    client.DELETE('/api/wishlist/{itemId}', { params: { path: { itemId: Number(row.id) } } }));
  if (result) rows.value = rows.value.filter((r) => r.id !== row.id);
}

// Gap stubs are on the server: show the notice and refresh the list without unmounting the cards.
async function gapsAdded(message: string) {
  error.value = '';
  notice.value = message;
  await load(true);
}

function gapsFailed(message: string) {
  notice.value = '';
  error.value = message;
}

onMounted(() => load());
</script>

<template>
  <v-container class="wishlist">
    <h1 class="bc-page-title">
      Wishlist
    </h1>

    <v-alert
      v-if="notice"
      type="success"
      closable
      class="mb-4"
      data-test="notice"
      @click:close="notice = ''"
    >
      {{ notice }}
    </v-alert>
    <v-alert
      v-if="error"
      type="error"
      class="mb-4"
      data-test="error"
    >
      {{ error }}
    </v-alert>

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

    <template v-else>
      <WishlistSearchCard
        :client="props.client"
        @add="addCandidate"
      />

      <WishlistGapsCard
        :client="props.client"
        @added="gapsAdded"
        @failed="gapsFailed"
      />

      <v-btn
        variant="outlined"
        class="mb-4"
        data-test="toggle-quick-add"
        @click="showQuickAdd = !showQuickAdd"
      >
        {{ showQuickAdd ? 'Cancel' : 'Quick add' }}
      </v-btn>

      <form
        v-if="showQuickAdd"
        class="wishlist__form"
        data-test="quick-add"
        @submit.prevent="add"
      >
        <p class="wishlist__secondary">
          Use Quick add for books the lookup search can't find: out-of-print, self-published, or anything not on Open Library / Google Books / Trove.
        </p>
        <v-row density="compact">
          <v-col
            cols="12"
            md="4"
          >
            <v-text-field
              v-model="title"
              label="Title"
              hide-details
              data-test="title-input"
            />
          </v-col>
          <v-col
            cols="12"
            md="3"
          >
            <v-text-field
              v-model="author"
              label="Author"
              hide-details
              data-test="author-input"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-text-field
              v-model="isbn"
              label="ISBN (optional)"
              hide-details
              data-test="isbn-input"
            />
          </v-col>
          <v-col
            cols="6"
            md="2"
          >
            <v-select
              v-model="priority"
              :items="priorities"
              label="Priority"
              hide-details
              data-test="priority-input"
            />
          </v-col>
          <v-col
            cols="12"
            md="1"
          >
            <v-btn
              type="submit"
              color="primary"
              block
              data-test="add"
            >
              Add
            </v-btn>
          </v-col>
        </v-row>
      </form>

      <p
        v-if="!rows.length"
        class="wishlist__secondary"
        data-test="empty"
      >
        Your wishlist is empty. Search for a book above to add one.
      </p>

      <div
        v-for="row in rows"
        :key="row.id"
        class="wishlist__row"
        data-test="row"
      >
        <img
          v-if="row.coverUrl"
          :src="row.coverUrl"
          alt=""
          loading="lazy"
          decoding="async"
          class="wishlist__cover"
        >
        <span
          v-else
          class="wishlist__cover wishlist__cover--none"
        >--</span>
        <div class="wishlist__body">
          <div
            class="wishlist__title"
            data-test="title"
          >
            {{ row.title }}
          </div>
          <div
            class="wishlist__secondary"
            data-test="author"
          >
            {{ row.author }}
          </div>
          <div class="wishlist__chips">
            <v-chip
              size="small"
              :color="priorityColors[row.priority]"
              data-test="priority"
            >
              {{ row.priority }}
            </v-chip>
            <v-chip
              v-if="row.isbn"
              size="small"
              variant="outlined"
              data-test="isbn"
            >
              {{ row.isbn }}
            </v-chip>
            <v-chip
              v-if="row.seriesName"
              size="small"
              variant="outlined"
              data-test="series"
            >
              {{ row.seriesName }}{{ row.seriesOrder != null ? ` #${row.seriesOrder}` : '' }}
            </v-chip>
          </div>
        </div>
        <div class="wishlist__actions">
          <v-btn
            size="small"
            color="success"
            title="Mark as bought: adds it to the library with a follow-up tag"
            data-test="bought"
            @click="bought(row)"
          >
            Bought
          </v-btn>
          <v-btn
            size="small"
            variant="outlined"
            color="error"
            title="Remove from list"
            data-test="remove"
            @click="remove(row)"
          >
            Remove
          </v-btn>
        </div>
      </div>
    </template>
  </v-container>
</template>

<style scoped>
.wishlist {
  max-width: var(--bc-page-width);
  padding: var(--bc-space-20);
}

.wishlist__form {
  background: var(--bc-color-aged-parchment);
  border-radius: var(--bc-radius);
  margin-bottom: var(--bc-space-16);
  padding: var(--bc-space-12);
}

.wishlist__row {
  align-items: center;
  border-bottom: 1px solid var(--bc-color-aged-parchment);
  display: flex;
  gap: var(--bc-space-12);
  padding: var(--bc-space-12) 0;
}

.wishlist__cover {
  border-radius: var(--bc-radius);
  display: block;
  flex-shrink: 0;
  height: var(--bc-cover-height);
  object-fit: cover;
  width: var(--bc-cover-width);
}

.wishlist__cover--none {
  align-items: center;
  background: var(--bc-color-aged-parchment);
  color: var(--bc-color-faded-ink);
  display: flex;
  justify-content: center;
}

.wishlist__body {
  flex: 1;
  min-width: 0;
}

.wishlist__title {
  font-weight: 500;
}

.wishlist__secondary {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
}

.wishlist__chips {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-4);
  margin-top: var(--bc-space-4);
}

.wishlist__actions {
  display: flex;
  flex-direction: column;
  flex-shrink: 0;
  gap: var(--bc-space-4);
}
</style>
