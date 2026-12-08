<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import { mdiDelete, mdiDeleteSweep } from '../theme/icons';
import DialogTitle from './DialogTitle.vue';
import { deletedMessage, filterAuthors, plural, type AuthorRow } from './authorList';
import { problemText } from '../api/problemText';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
const authors = ref<AuthorRow[]>([]);
const search = ref('');
const showAliases = ref(true);
const unusedOnly = ref(false);
// One success line or one error per action, under the filters.
const notice = ref('');
const error = ref('');
const busy = ref(false);
// What the confirm dialog is asking about: one author, or every shown unused row.
// The dialog's own state is `confirmOpen`, so what it asks stays put while it fades out.
const confirming = ref<{ kind: 'one'; author: AuthorRow } | { kind: 'all'; count: number } | null>(null);
const confirmOpen = ref(false);

const filtered = computed(() => filterAuthors(authors.value, {
  search: search.value,
  showAliases: showAliases.value,
  unusedOnly: unusedOnly.value,
}));
const shownUnused = computed(() => filtered.value.filter((a) => a.isUnused));

function api(): ApiClient {
  return props.client ?? getApiClient();
}

async function load() {
  try {
    const { data, response } = await api().GET('/api/authors');
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    authors.value = data;
    state.value = { status: 'ready' };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

// Resolves to the server's success message, or why the author was not deleted.
async function deleteOne(id: number): Promise<{ message: string } | { failure: string }> {
  try {
    const { data, response, error: problem } = await api().DELETE('/api/authors/{id}', { params: { path: { id } } });
    if (response.ok) return { message: data?.message ?? 'Deleted.' };
    return { failure: problemText(problem) || `The server answered ${response.status}.` };
  } catch {
    return { failure: 'Could not reach the server. Check your connection and try again.' };
  }
}

async function confirmed() {
  const asked = confirming.value;
  confirmOpen.value = false;
  if (!asked || busy.value) return;
  busy.value = true;
  notice.value = '';
  error.value = '';
  try {
    if (asked.kind === 'one') {
      const result = await deleteOne(Number(asked.author.id));
      if ('failure' in result) error.value = result.failure;
      else notice.value = result.message;
    } else {
      const errors: string[] = [];
      let deleted = 0;
      for (const author of shownUnused.value) {
        const result = await deleteOne(Number(author.id));
        if ('failure' in result) errors.push(result.failure);
        else deleted++;
      }
      notice.value = deleted ? deletedMessage(deleted) : '';
      error.value = errors.join(' ');
    }
  } finally {
    busy.value = false;
  }
  await load();
}

onMounted(load);
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Authors
    </h1>
    <p class="text-body-medium text-medium-emphasis mb-3">
      Each author has its own row. Pen names are linked back to a canonical author so totals roll together.
      Open a row to rename, link or unlink aliases, and browse works or books. Switch on Unused only to
      find authors with no works and no pen names, and delete them.
    </p>

    <v-sheet
      elevation="1"
      class="pa-3 mb-3"
    >
      <v-text-field
        v-model="search"
        label="Search"
        placeholder="Author name or pen name..."
        clearable
        hide-details
        data-test="search"
      />
      <div class="d-flex flex-wrap ga-4">
        <v-switch
          v-model="showAliases"
          label="Show alias rows"
          color="primary"
          hide-details
          data-test="show-aliases"
        />
        <v-switch
          v-model="unusedOnly"
          label="Unused only"
          color="primary"
          hide-details
          data-test="unused-only"
        />
      </div>
    </v-sheet>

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
      v-else-if="!authors.length"
      class="d-flex flex-column align-center ga-2 pa-6 text-medium-emphasis"
      data-test="empty"
    >
      <p>No authors yet — add a book to seed the list.</p>
      <v-btn
        :to="{ name: 'add' }"
        color="primary"
        size="small"
      >
        Add a book
      </v-btn>
    </div>

    <p
      v-else-if="!filtered.length"
      class="text-medium-emphasis"
      data-test="no-match"
    >
      No authors match the current filter.
    </p>

    <template v-else>
      <v-btn
        v-if="unusedOnly"
        variant="outlined"
        color="error"
        size="small"
        class="mb-2"
        :prepend-icon="mdiDeleteSweep"
        :disabled="busy"
        data-test="delete-all"
        @click="confirming = { kind: 'all', count: shownUnused.length }; confirmOpen = true"
      >
        Delete all shown ({{ filtered.length }})
      </v-btn>

      <v-sheet elevation="1">
        <div
          v-for="author in filtered"
          :key="author.id"
          class="author-row d-flex align-center ga-3 pa-3"
          data-test="row"
        >
          <router-link
            :to="{ name: 'author-detail', params: { id: String(author.id) } }"
            class="author-row__name font-weight-medium text-decoration-none text-high-emphasis flex-grow-1"
            data-test="name"
          >
            {{ author.name }}
          </router-link>
          <v-chip
            size="small"
            variant="text"
            :color="author.canonicalAuthorId != null ? 'info' : undefined"
            class="d-none d-md-inline-flex"
            data-test="chip"
          >
            {{ author.canonicalAuthorId != null ? `alias of ${author.canonicalName}` : 'canonical' }}
          </v-chip>
          <span
            class="text-body-medium text-medium-emphasis"
            data-test="works"
          >{{ plural(Number(author.workCount), 'work') }}</span>
          <span
            class="text-body-medium text-medium-emphasis d-none d-md-inline"
            data-test="books"
          >{{ plural(Number(author.bookCount), 'book') }}</span>
          <span
            class="text-body-medium text-medium-emphasis d-none d-md-inline"
            data-test="series"
          >{{ Number(author.seriesCount) }} series</span>
          <v-btn
            v-if="author.isUnused"
            :icon="mdiDelete"
            variant="text"
            color="error"
            size="small"
            title="Delete this unused author"
            :aria-label="`Delete ${author.name}`"
            :disabled="busy"
            data-test="delete"
            @click="confirming = { kind: 'one', author }; confirmOpen = true"
          />
        </div>
      </v-sheet>
    </template>

    <v-dialog
      :model-value="confirmOpen"
      max-width="420"
      @update:model-value="confirmOpen = false"
    >
      <v-card data-test="confirm">
        <DialogTitle
          v-if="confirming?.kind === 'one'"
          @close="confirmOpen = false"
        >
          Delete this author?
        </DialogTitle>
        <DialogTitle
          v-else
          @close="confirmOpen = false"
        >
          Delete {{ plural(confirming?.kind === 'all' ? confirming.count : 0, 'unused author') }}?
        </DialogTitle>
        <v-card-text v-if="confirming?.kind === 'one'">
          "{{ confirming.author.name }}" is not credited on any work and has no pen names. It will be deleted. This can't be undone.
        </v-card-text>
        <v-card-text v-else>
          None of them is credited on a work or has a pen name. They will be deleted. This can't be undone.
        </v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn
            data-test="confirm-cancel"
            @click="confirmOpen = false"
          >
            Cancel
          </v-btn>
          <v-btn
            color="error"
            data-test="confirm-yes"
            @click="confirmed"
          >
            Delete
          </v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>
  </v-container>
</template>

<style scoped>
.author-row {
  border-bottom: 1px solid var(--bc-color-aged-parchment);
}

.author-row__name {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
