<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import { buildTree, mergeTargets, moveSummary, parentOptions, workCountText, type GenreItem } from './genreTree';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type Sent = { data?: { message: string }; error?: unknown; response: Response };

const genres = ref<GenreItem[]>([]);
const loaded = ref(false);
const notice = ref('');
const error = ref('');
const busy = ref(false);
const newName = ref('');
const newParentId = ref<number | null>(null);
const renamingId = ref<number | null>(null);
const renamingName = ref('');
const pendingMerge = ref<{ sourceId: number; target: GenreItem } | null>(null);

const rows = computed(() => buildTree(genres.value));
const parents = computed(() => parentOptions(rows.value));

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/genres');
    if (data) genres.value = data;
    else error.value = `Could not load the genres. The server answered ${response.status}.`;
  } catch {
    error.value = 'Could not load the genres. Check your connection and try again.';
  }
  loaded.value = true;
}

// Sends one change; a success shows the server's message and reloads, a refusal shows its text.
async function change(send: () => Promise<Sent>): Promise<boolean> {
  if (busy.value) return false;
  busy.value = true;
  notice.value = '';
  error.value = '';
  try {
    const { data, error: problem, response } = await send();
    if (!data) {
      error.value = problemText(problem) || `The change was not made. The server answered ${response.status}.`;
      return false;
    }
    notice.value = data.message;
    await load();
    return true;
  } catch {
    error.value = 'The change was not made. Check your connection and try again.';
    return false;
  } finally {
    busy.value = false;
  }
}

async function add() {
  const added = await change(() => api().POST('/api/genres', { body: { name: newName.value, parentGenreId: newParentId.value } }));
  if (added) newName.value = '';
}

function startRename(genre: GenreItem) {
  renamingId.value = Number(genre.id);
  renamingName.value = genre.name;
  pendingMerge.value = null;
}

async function saveRename(id: number) {
  await change(() => api().PUT('/api/genres/{id}/name', { params: { path: { id } }, body: { name: renamingName.value } }));
  renamingId.value = null;
}

function startMerge(sourceId: number, target: GenreItem | null) {
  if (!target) return;
  pendingMerge.value = { sourceId, target };
  renamingId.value = null;
}

async function confirmMerge(sourceId: number, targetGenreId: number) {
  await change(() => api().POST('/api/genres/{id}/merge', { params: { path: { id: sourceId } }, body: { targetGenreId } }));
  pendingMerge.value = null;
}

async function remove(id: number) {
  await change(() => api().DELETE('/api/genres/{id}', { params: { path: { id } } }));
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Genres
    </h1>
    <p class="text-body-medium text-medium-emphasis mb-3">
      Every genre, with sub-genres beneath their parent and the number of works that carry each one.
      Add a genre, rename it, merge it into another to collapse duplicates, or delete one nothing uses.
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
    <template v-else>
      <div
        class="d-flex flex-wrap ga-2 align-center mb-3"
        data-test="genre-add"
      >
        <v-text-field
          v-model="newName"
          label="New genre"
          density="compact"
          hide-details
          data-test="new-name"
        />
        <v-select
          v-model="newParentId"
          :items="parents"
          label="Under"
          density="compact"
          hide-details
          data-test="new-parent"
        />
        <v-btn
          color="primary"
          :disabled="busy"
          data-test="add"
          @click="add"
        >
          Add genre
        </v-btn>
      </div>

      <p
        v-if="!rows.length"
        class="text-medium-emphasis py-3"
        data-test="empty"
      >
        No genres yet. Add one above.
      </p>
      <v-sheet
        v-else
        elevation="1"
      >
        <div
          v-for="{ genre, depth } in rows"
          :key="Number(genre.id)"
          class="pa-3"
          :style="{ paddingLeft: `${0.75 + depth * 2}rem` }"
          data-test="genre-row"
        >
          <div class="d-flex align-center ga-2 mb-2">
            <span class="flex-grow-1 font-weight-medium">{{ genre.name }}</span>
            <span
              class="text-body-medium text-medium-emphasis"
              data-test="work-count"
            >{{ workCountText(genre.workCount) }}</span>
          </div>

          <div
            v-if="renamingId === Number(genre.id)"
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
              @click="saveRename(Number(genre.id))"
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
            v-else-if="pendingMerge?.sourceId === Number(genre.id)"
            class="d-flex flex-wrap ga-2 align-center"
            data-test="merge-confirm"
          >
            <span>
              Merge <strong>{{ genre.name }}</strong> into <strong>{{ pendingMerge.target.name }}</strong> —
              moves {{ moveSummary(genre) }} and deletes <strong>{{ genre.name }}</strong>. This can't be undone.
            </span>
            <v-btn
              color="error"
              :disabled="busy"
              data-test="merge-go"
              @click="confirmMerge(Number(genre.id), Number(pendingMerge.target.id))"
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
              @click="startRename(genre)"
            >
              Rename
            </v-btn>
            <v-autocomplete
              :model-value="null"
              :items="mergeTargets(genres, Number(genre.id))"
              item-title="name"
              return-object
              label="Merge into…"
              density="compact"
              hide-details
              clearable
              class="bc-merge-into"
              data-test="merge-into"
              @update:model-value="startMerge(Number(genre.id), $event)"
            />
            <v-btn
              v-if="Number(genre.workCount) === 0 && Number(genre.childCount) === 0"
              color="error"
              variant="outlined"
              :disabled="busy"
              data-test="delete"
              @click="remove(Number(genre.id))"
            >
              Delete
            </v-btn>
          </div>
        </div>
      </v-sheet>
    </template>
  </v-container>
</template>

<style scoped>
/* The merge field keeps room for a genre's name: on a phone, Delete wraps onto
   its own line rather than squeezing the field. */
.bc-merge-into {
  flex: 1 1 12rem;
  min-width: 12rem;
}
</style>
