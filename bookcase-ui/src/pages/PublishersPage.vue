<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import { mdiBookOpenPageVariant, mdiChevronDown, mdiChevronUp } from '../theme/icons';
import { splitWords } from './bookDetailFormat';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type Publisher = { id: number | string; name: string; editionCount: number | string };
type Edition = {
  id: number | string;
  bookId: number | string;
  bookTitle: string;
  isbn: null | string;
  format: string;
  datePrinted: null | string;
  coverUrl: null | string;
  copyCount: number | string;
};
type Sent = { data?: { message: string }; error?: unknown; response: Response };

const publishers = ref<Publisher[]>([]);
const loaded = ref(false);
const notice = ref('');
const error = ref('');
const busy = ref(false);
const expanded = ref<number[]>([]);
const editions = ref<Record<number, Edition[]>>({});
const renamingId = ref<number | null>(null);
const renamingName = ref('');
const pendingMerge = ref<{ sourceId: number; target: Publisher } | null>(null);

const editionsText = (count: number | string) => (Number(count) === 1 ? '1 edition' : `${count} editions`);
const copiesText = (count: number | string) => (Number(count) === 1 ? '1 copy' : `${count} copies`);
const mergeTargets = (sourceId: number) => publishers.value.filter((p) => Number(p.id) !== sourceId);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/publishers');
    if (data) publishers.value = data;
    else error.value = `Could not load the publishers. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not load the publishers. Check your connection and try again.';
  }
  loaded.value = true;
}

async function loadEditions(id: number) {
  try {
    const { data, response } = await api().GET('/api/publishers/{id}/editions', { params: { path: { id } } });
    if (data) editions.value[id] = data.editions;
    else error.value = `Could not load the editions. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not load the editions. Check your connection and try again.';
  }
}

// The editions load the first time a publisher opens.
async function toggle(id: number) {
  if (expanded.value.includes(id)) {
    expanded.value = expanded.value.filter((open) => open !== id);
    return;
  }
  expanded.value.push(id);
  if (!(id in editions.value)) await loadEditions(id);
}

// Sends one change; a success shows the server's message and reloads, a refusal shows its text.
async function change(send: () => Promise<Sent>) {
  if (busy.value) return;
  busy.value = true;
  notice.value = '';
  error.value = '';
  try {
    const { data, error: problem, response } = await send();
    if (!data) {
      error.value = problemText(problem) || `The change was not made. The server answered ${response.status}.`;
      return;
    }
    notice.value = data.message;
    editions.value = {};
    await load();
    expanded.value = expanded.value.filter((id) => publishers.value.some((p) => Number(p.id) === id));
    await Promise.all(expanded.value.map(loadEditions));
  } catch {
    error.value = 'The change was not made. Check your connection and try again.';
  } finally {
    busy.value = false;
  }
}

function startRename(publisher: Publisher) {
  renamingId.value = Number(publisher.id);
  renamingName.value = publisher.name;
  pendingMerge.value = null;
}

async function saveRename(id: number) {
  await change(() => api().PUT('/api/publishers/{id}/name', { params: { path: { id } }, body: { name: renamingName.value } }));
  renamingId.value = null;
}

function startMerge(sourceId: number, target: Publisher | null) {
  if (!target) return;
  pendingMerge.value = { sourceId, target };
  renamingId.value = null;
}

async function confirmMerge(sourceId: number, targetPublisherId: number) {
  await change(() => api().POST('/api/publishers/{id}/merge', { params: { path: { id: sourceId } }, body: { targetPublisherId } }));
  pendingMerge.value = null;
}

async function remove(id: number) {
  await change(() => api().DELETE('/api/publishers/{id}', { params: { path: { id } } }));
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Publishers
    </h1>
    <p
      class="text-body-2 text-medium-emphasis mb-3"
      data-test="help"
    >
      Every publisher that currently attaches to an edition. Rename in place to fix typos, delete when
      nothing references a publisher, or merge "Tor" into "Tor Books" (or vice-versa) to collapse
      duplicates — the target absorbs all editions and the source is deleted.
    </p>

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
    <v-alert
      v-if="error"
      type="error"
      class="mb-3"
      data-test="error"
    >
      {{ error }}
    </v-alert>

    <div
      v-if="!loaded"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>
    <div
      v-else-if="!publishers.length"
      class="d-flex flex-column align-center ga-2 pa-6 text-medium-emphasis"
      data-test="empty"
    >
      <p>No publishers yet — add a book with a publisher to seed the list.</p>
      <v-btn
        :to="{ name: 'add' }"
        color="primary"
        size="small"
        data-test="add-book"
      >
        Add a book
      </v-btn>
    </div>
    <v-sheet
      v-else
      elevation="1"
    >
      <div
        v-for="publisher in publishers"
        :key="Number(publisher.id)"
        data-test="publisher-row"
      >
        <div
          class="d-flex align-center ga-2 pa-3"
          style="cursor: pointer"
          data-test="publisher-header"
          @click="toggle(Number(publisher.id))"
        >
          <v-icon
            :icon="expanded.includes(Number(publisher.id)) ? mdiChevronUp : mdiChevronDown"
            size="small"
          />
          <span class="flex-grow-1 font-weight-medium">{{ publisher.name }}</span>
          <span
            class="text-body-2 text-medium-emphasis"
            data-test="edition-count"
          >{{ editionsText(publisher.editionCount) }}</span>
        </div>

        <div class="px-3 pb-3">
          <div
            v-if="renamingId === Number(publisher.id)"
            class="d-flex flex-wrap ga-2 align-center"
          >
            <v-text-field
              v-model="renamingName"
              label="Name"
              density="compact"
              hide-details
              data-test="rename-name"
            />
            <v-btn
              color="primary"
              :disabled="busy"
              data-test="rename-save"
              @click="saveRename(Number(publisher.id))"
            >
              Save
            </v-btn>
            <v-btn
              data-test="rename-cancel"
              @click="renamingId = null"
            >
              Cancel
            </v-btn>
          </div>
          <div
            v-else-if="pendingMerge?.sourceId === Number(publisher.id)"
            class="d-flex flex-wrap ga-2 align-center"
            data-test="merge-confirm"
          >
            <span>
              Merge <strong>{{ publisher.name }}</strong> into <strong>{{ pendingMerge.target.name }}</strong> —
              reassigns {{ editionsText(publisher.editionCount) }} and deletes <strong>{{ publisher.name }}</strong>. This can't be undone.
            </span>
            <v-btn
              color="error"
              :disabled="busy"
              data-test="merge-go"
              @click="confirmMerge(Number(publisher.id), Number(pendingMerge.target.id))"
            >
              Confirm merge
            </v-btn>
            <v-btn
              data-test="merge-cancel"
              @click="pendingMerge = null"
            >
              Cancel
            </v-btn>
          </div>
          <div
            v-else
            class="d-flex flex-wrap ga-2 align-center"
          >
            <v-btn
              variant="outlined"
              data-test="rename"
              @click="startRename(publisher)"
            >
              Rename
            </v-btn>
            <v-autocomplete
              :model-value="null"
              :items="mergeTargets(Number(publisher.id))"
              item-title="name"
              return-object
              label="Merge into…"
              density="compact"
              hide-details
              clearable
              data-test="merge-into"
              @update:model-value="startMerge(Number(publisher.id), $event)"
            />
            <v-btn
              v-if="Number(publisher.editionCount) === 0"
              color="error"
              variant="outlined"
              :disabled="busy"
              data-test="delete"
              @click="remove(Number(publisher.id))"
            >
              Delete
            </v-btn>
          </div>
        </div>

        <div
          v-if="expanded.includes(Number(publisher.id))"
          class="px-3 pb-3"
          data-test="editions"
        >
          <div
            v-if="!editions[Number(publisher.id)]"
            class="d-flex justify-center pa-3"
          >
            <v-progress-circular
              indeterminate
              size="small"
              color="primary"
            />
          </div>
          <p
            v-else-if="!editions[Number(publisher.id)]!.length"
            class="text-body-2 text-medium-emphasis"
            data-test="no-editions"
          >
            No editions reference this publisher.
          </p>
          <router-link
            v-for="edition in editions[Number(publisher.id)]"
            v-else
            :key="Number(edition.id)"
            :to="{ name: 'book-detail', params: { id: String(edition.bookId) } }"
            class="d-flex align-center ga-3 py-1 text-decoration-none"
            data-test="edition"
          >
            <img
              v-if="edition.coverUrl"
              :src="edition.coverUrl"
              :alt="edition.bookTitle"
              width="36"
              height="52"
              loading="lazy"
              decoding="async"
              style="object-fit: cover; border-radius: 2px"
            >
            <v-icon
              v-else
              :icon="mdiBookOpenPageVariant"
            />
            <div style="min-width: 0">
              <div>{{ edition.bookTitle }}</div>
              <div class="text-caption text-medium-emphasis d-flex flex-wrap ga-3">
                <span>{{ splitWords(edition.format) }}</span>
                <span v-if="edition.datePrinted">{{ edition.datePrinted.slice(0, 4) }}</span>
                <span v-if="edition.isbn">ISBN {{ edition.isbn }}</span>
                <span>{{ copiesText(edition.copyCount) }}</span>
              </div>
            </div>
          </router-link>
        </div>
        <v-divider />
      </div>
    </v-sheet>
  </v-container>
</template>
