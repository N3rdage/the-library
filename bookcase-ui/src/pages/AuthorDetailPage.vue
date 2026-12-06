<script setup lang="ts">
import { ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { mdiArrowLeft, mdiPencil } from '../theme/icons';
import { plural } from './authorList';
import { problemText } from '../api/problemText';

type Result = components['schemas']['AuthorDetailResult'];

// `client` lets tests stand in for the server.
const props = defineProps<{ id: string; client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'not-found' }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const result = ref<Result | null>(null);
const viewMode = ref<'works' | 'books'>('works');
const editing = ref(false);
const renameInput = ref('');
// One success line or one error per action, with the rename and alias controls.
const notice = ref('');
const error = ref('');
const busy = ref(false);
let loadToken = 0;

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const unreachable = 'Could not reach the server. Check your connection and try again.';

async function load() {
  const token = ++loadToken;
  const id = Number(props.id);
  try {
    const { data, response } = await api().GET('/api/authors/{id}', { params: { path: { id } } });
    if (token !== loadToken) return;
    if (data) {
      result.value = data;
      state.value = { status: 'ready' };
    } else if (response.status === 404) {
      result.value = null;
      state.value = { status: 'not-found' };
    } else {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
    }
  } catch {
    if (token === loadToken) state.value = { status: 'failed', message: unreachable };
  }
}

async function enter() {
  state.value = { status: 'loading' };
  result.value = null;
  editing.value = false;
  notice.value = '';
  error.value = '';
  await load();
}

// Runs one write; its server message (or refusal) is the page's one notice (or error), then the detail reloads.
async function act(
  send: () => Promise<{ data?: { message: string }; response: Response; error?: unknown }>,
): Promise<boolean> {
  if (busy.value) return false;
  busy.value = true;
  notice.value = '';
  error.value = '';
  let ok = false;
  try {
    const { data, response, error: problem } = await send();
    if (response.ok) {
      notice.value = data?.message ?? 'Done.';
      ok = true;
    } else {
      error.value = problemText(problem) || `The server answered ${response.status}.`;
    }
  } catch {
    error.value = unreachable;
  } finally {
    busy.value = false;
  }
  await load();
  return ok;
}

function startRename() {
  renameInput.value = result.value?.header.name ?? '';
  editing.value = true;
}

async function saveRename() {
  const id = Number(props.id);
  const saved = await act(() => api().PUT('/api/authors/{id}/name', { params: { path: { id } }, body: { name: renameInput.value } }));
  if (saved) editing.value = false;
}

function promote() {
  const id = Number(props.id);
  return act(() => api().POST('/api/authors/{id}/promote', { params: { path: { id } } }));
}

function markAlias(canonicalId: number | string | null) {
  if (canonicalId == null) return;
  const id = Number(props.id);
  return act(() => api().POST('/api/authors/{id}/alias-of', {
    params: { path: { id } },
    body: { canonicalAuthorId: Number(canonicalId) },
  }));
}

watch(() => props.id, enter, { immediate: true });
</script>

<template>
  <v-container max-width="960">
    <router-link
      :to="{ name: 'authors' }"
      class="d-inline-flex align-center mb-3 text-decoration-none"
      data-test="back"
    >
      <v-icon
        :icon="mdiArrowLeft"
        size="small"
        class="mr-1"
      />
      Authors
    </router-link>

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
      v-else-if="state.status === 'not-found'"
      type="warning"
      data-test="not-found"
    >
      No author found with id {{ id }}.
    </v-alert>

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <template v-else-if="result">
      <v-alert
        v-if="notice"
        type="success"
        density="compact"
        closable
        class="mb-3"
        data-test="notice"
        @click:close="notice = ''"
      >
        {{ notice }}
      </v-alert>

      <v-sheet
        elevation="1"
        class="pa-3 mb-3"
      >
        <div class="d-flex flex-wrap align-center ga-2 mb-2">
          <h1
            class="bc-page-title flex-grow-1"
            data-test="name"
          >
            {{ result.header.name }}
          </h1>
          <v-chip
            v-if="result.header.canonicalAuthorId != null"
            size="small"
            variant="text"
            color="info"
            data-test="chip"
          >
            alias of
            <router-link
              :to="{ name: 'author-detail', params: { id: String(result.header.canonicalAuthorId) } }"
              class="ml-1"
              data-test="canonical-link"
            >
              {{ result.header.canonicalName }}
            </router-link>
          </v-chip>
          <v-chip
            v-else
            size="small"
            variant="text"
            data-test="chip"
          >
            canonical
          </v-chip>
        </div>

        <div
          v-if="editing"
          class="d-flex flex-wrap align-center ga-2 mb-2"
        >
          <v-text-field
            v-model="renameInput"
            density="compact"
            hide-details
            max-width="320"
            aria-label="Author name"
            data-test="rename-input"
            @keydown.enter="saveRename"
          />
          <v-btn
            color="primary"
            size="small"
            :disabled="busy"
            data-test="rename-save"
            @click="saveRename"
          >
            Save
          </v-btn>
          <v-btn
            size="small"
            variant="text"
            data-test="rename-cancel"
            @click="editing = false"
          >
            Cancel
          </v-btn>
        </div>
        <div
          v-else
          class="d-flex flex-wrap align-center ga-2 mb-2"
        >
          <v-btn
            variant="outlined"
            size="small"
            :prepend-icon="mdiPencil"
            :disabled="busy"
            data-test="rename"
            @click="startRename"
          >
            Rename
          </v-btn>
          <v-btn
            v-if="result.header.canonicalAuthorId != null"
            variant="outlined"
            size="small"
            :disabled="busy"
            data-test="promote"
            @click="promote"
          >
            Promote to canonical
          </v-btn>
          <v-select
            v-else
            :model-value="null"
            :items="result.canonicalCandidates"
            item-title="name"
            item-value="id"
            label="Mark as alias of…"
            density="compact"
            hide-details
            max-width="280"
            :disabled="busy"
            data-test="alias-select"
            @update:model-value="markAlias"
          />
        </div>

        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-2"
          data-test="error"
        >
          {{ error }}
        </v-alert>

        <p
          v-if="result.detail.aliasNames.length"
          class="text-caption text-medium-emphasis"
          data-test="aliases"
        >
          Including {{ result.detail.aliasNames.length }} {{ result.detail.aliasNames.length === 1 ? 'alias' : 'aliases' }}:
          {{ result.detail.aliasNames.join(', ') }}
        </p>
      </v-sheet>

      <div class="d-flex ga-2 mb-2">
        <v-chip
          size="small"
          :color="viewMode === 'works' ? 'primary' : undefined"
          :variant="viewMode === 'works' ? 'flat' : 'outlined'"
          data-test="works-toggle"
          @click="viewMode = 'works'"
        >
          Works ({{ result.detail.works.length }})
        </v-chip>
        <v-chip
          size="small"
          :color="viewMode === 'books' ? 'primary' : undefined"
          :variant="viewMode === 'books' ? 'flat' : 'outlined'"
          data-test="books-toggle"
          @click="viewMode = 'books'"
        >
          Books ({{ result.detail.books.length }})
        </v-chip>
      </div>

      <template v-if="viewMode === 'works'">
        <p
          v-if="!result.detail.works.length"
          class="text-body-2 text-medium-emphasis"
          data-test="no-works"
        >
          No works recorded for this author.
        </p>
        <v-sheet
          v-else
          elevation="1"
        >
          <div
            v-for="work in result.detail.works"
            :key="work.id"
            class="author-item pa-2"
            data-test="work"
          >
            <div class="d-flex flex-wrap align-center ga-2">
              <span
                v-if="work.seriesOrderLabel"
                class="text-body-2 text-medium-emphasis"
                data-test="work-order"
              >#{{ work.seriesOrderLabel }}</span>
              <span
                class="font-weight-medium"
                data-test="work-title"
              >{{ work.title }}</span>
              <v-chip
                v-if="work.writtenAs"
                size="small"
                variant="text"
                color="info"
                data-test="work-as"
              >
                as {{ work.writtenAs }}
              </v-chip>
            </div>
            <div
              v-if="work.subtitle"
              class="text-caption text-medium-emphasis font-italic"
              data-test="work-subtitle"
            >
              {{ work.subtitle }}
            </div>
            <div class="d-flex flex-wrap ga-3 text-caption text-medium-emphasis">
              <span
                v-if="work.firstPublishedDisplay"
                data-test="work-published"
              >First published {{ work.firstPublishedDisplay }}</span>
              <span
                v-if="work.seriesName"
                data-test="work-series"
              >{{ work.seriesType === 'Collection' ? 'Collection' : 'Series' }}: {{ work.seriesName }}</span>
            </div>
            <div
              v-if="work.inBooks.length"
              class="d-flex flex-wrap ga-2 text-caption"
              data-test="work-books"
            >
              <span class="text-medium-emphasis">In:</span>
              <router-link
                v-for="book in work.inBooks"
                :key="book.id"
                :to="{ name: 'book-detail', params: { id: String(book.id) } }"
              >
                {{ book.title }}
              </router-link>
            </div>
          </div>
        </v-sheet>
      </template>

      <template v-else>
        <p
          v-if="!result.detail.books.length"
          class="text-body-2 text-medium-emphasis"
          data-test="no-books"
        >
          No books recorded for this author.
        </p>
        <v-sheet
          v-else
          elevation="1"
        >
          <router-link
            v-for="book in result.detail.books"
            :key="book.id"
            :to="{ name: 'book-detail', params: { id: String(book.id) } }"
            class="author-item d-flex align-center ga-3 pa-2 text-decoration-none text-high-emphasis"
            data-test="book"
          >
            <img
              v-if="book.coverUrl"
              :src="book.coverUrl"
              :alt="book.title"
              width="36"
              height="52"
              loading="lazy"
              decoding="async"
              class="author-cover"
              data-test="book-cover"
            >
            <span
              v-else
              class="author-cover"
              aria-hidden="true"
            />
            <span class="flex-grow-1 min-width-0">
              <span
                class="d-block"
                data-test="book-title"
              >{{ book.title }}</span>
              <span
                class="d-block text-caption text-medium-emphasis"
                data-test="book-counts"
              >{{ plural(Number(book.editionCount), 'edition') }} · {{ Number(book.copyCount) === 1 ? '1 copy' : `${Number(book.copyCount)} copies` }}</span>
            </span>
          </router-link>
        </v-sheet>
      </template>
    </template>
  </v-container>
</template>

<style scoped>
.author-item {
  border-bottom: 1px solid var(--bc-color-aged-parchment);
}

.author-cover {
  flex: 0 0 auto;
  width: 36px;
  height: 52px;
  object-fit: cover;
  border-radius: 2px;
  background: var(--bc-color-aged-parchment);
}

.min-width-0 {
  min-width: 0;
}
</style>
