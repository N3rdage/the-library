<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import type { components } from '../api/schema';
import GenrePicker from './GenrePicker.vue';
import type { GenrePickerOption } from './pickerItems';
import { problemText } from '../api/problemText';

type Role = components['schemas']['AuthorRole'];
type Contributor = components['schemas']['ContributorInput'];
type WorkSearchResult = components['schemas']['WorkSearchResult'];

// Add work: type a title to attach a work already in the library, or fill in
// the rest and save a new one. The server is the authority on every rule; the
// checks here only keep Save from a sure refusal.
const props = defineProps<{ bookId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const minimumQuery = 2;
const debounceMs = 250;
// Every role but Author, which is what the authors chips are.
const roles: Role[] = ['Editor', 'Translator', 'Illustrator', 'Adaptor', 'Compiler', 'Foreword', 'Contributor'];

const saving = ref(false);
const error = ref('');
const title = ref('');
const subtitle = ref('');
const authors = ref<string[]>([]);
const contributors = ref<Contributor[]>([]);
const contributorName = ref('');
const contributorRole = ref<Role>('Editor');
const firstPublished = ref('');
const genreIds = ref<number[]>([]);
const genreOptions = ref<GenrePickerOption[]>([]);
const genresUnavailable = ref(false);
const suggestions = ref<WorkSearchResult[]>([]);
let timer: ReturnType<typeof setTimeout> | undefined;
let latest = 0;

function api(): ApiClient {
  return props.client ?? getApiClient();
}

const canSave = computed(() => !saving.value
  && title.value.trim() !== ''
  && (authors.value.some((a) => a.trim() !== '') || contributors.value.length > 0));

function reset() {
  title.value = '';
  subtitle.value = '';
  authors.value = [];
  contributors.value = [];
  contributorName.value = '';
  contributorRole.value = 'Editor';
  firstPublished.value = '';
  genreIds.value = [];
  suggestions.value = [];
  error.value = '';
}

async function loadGenres() {
  try {
    const { data } = await api().GET('/api/genres/options');
    genreOptions.value = data ?? [];
    genresUnavailable.value = !data;
  } catch {
    genreOptions.value = [];
    genresUnavailable.value = true;
  }
}

watch(open, (isOpen) => {
  clearTimeout(timer);
  if (!isOpen) return;
  reset();
  void loadGenres();
}, { immediate: true });

// Works already on this book are left out by the server.
watch(() => title.value.trim(), (query) => {
  clearTimeout(timer);
  const thisSearch = ++latest;
  if (query.length < minimumQuery) {
    suggestions.value = [];
    return;
  }
  timer = setTimeout(async () => {
    try {
      const { data } = await api().GET('/api/works/search', {
        params: { query: { q: query, bookId: props.bookId } },
      });
      if (thisSearch === latest) suggestions.value = data ?? [];
    } catch {
      if (thisSearch === latest) suggestions.value = [];
    }
  }, debounceMs);
});

onBeforeUnmount(() => clearTimeout(timer));

function suggestionDetail(work: WorkSearchResult) {
  const count = Number(work.bookCount);
  return `${work.authorName} · in ${count} ${count === 1 ? 'book' : 'books'}`;
}

function addContributor() {
  const name = contributorName.value.trim();
  if (!name) return;
  contributors.value = [...contributors.value, { name, role: contributorRole.value }];
  contributorName.value = '';
}

async function attach(work: WorkSearchResult) {
  if (saving.value) return;
  saving.value = true;
  error.value = '';
  try {
    const { error: body, response } = await api().POST('/api/books/{bookId}/works/attach', {
      params: { path: { bookId: props.bookId } },
      body: { workId: Number(work.id) },
    });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      error.value = problemText(body) || `Could not attach the work. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not attach the work. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  try {
    const { error: body, response } = await api().POST('/api/books/{bookId}/works', {
      params: { path: { bookId: props.bookId } },
      body: {
        title: title.value,
        subtitle: subtitle.value,
        authors: authors.value.map((a) => a.trim()).filter((a) => a !== ''),
        contributors: contributors.value,
        firstPublished: firstPublished.value,
        genreIds: genreIds.value,
      },
    });
    if (response.ok) {
      open.value = false;
      emit('saved');
    } else {
      error.value = problemText(body) || `Could not save the work. The server answered ${response.status}.`;
    }
  } catch {
    error.value = 'Could not save the work. Check your connection and try again.';
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="600"
    scrollable
  >
    <v-card data-test="add-work-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        Add work
      </DialogTitle>
      <v-card-text>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="dialog-error"
        >
          {{ error }}
        </v-alert>
        <div class="text-body-medium mb-2">
          Start typing a title. If it is already in the library, pick it to attach it. Otherwise fill in the rest and save it as new.
        </div>
        <v-text-field
          v-model="title"
          label="Title"
          data-test="work-title"
        />
        <v-list
          v-if="suggestions.length"
          density="compact"
          class="mb-4"
          aria-label="Works already in the library"
          data-test="work-suggestions"
        >
          <v-list-item
            v-for="work in suggestions"
            :key="work.id"
            :title="`${work.title}${work.firstPublishedYear == null ? '' : ` (${work.firstPublishedYear})`}`"
            :subtitle="suggestionDetail(work)"
            :disabled="saving"
            :aria-label="`Attach ${work.title}`"
            data-test="work-suggestion"
            @click="attach(work)"
          />
        </v-list>
        <v-text-field
          v-model="subtitle"
          label="Subtitle (optional)"
          data-test="work-subtitle"
        />
        <v-combobox
          v-model="authors"
          multiple
          chips
          closable-chips
          label="Authors"
          hint="Type a name and press Enter. Leave blank for edited works (dictionaries, anthologies, etc.)"
          persistent-hint
          class="mb-4"
          data-test="work-authors"
        />
        <div class="text-body-small mb-1">
          Other contributors: editor, translator, illustrator, etc.
        </div>
        <div
          v-if="contributors.length"
          class="d-flex flex-wrap ga-1 mb-2"
        >
          <v-chip
            v-for="(c, index) in contributors"
            :key="`${index}-${c.role}-${c.name}`"
            closable
            data-test="work-contributor"
            @click:close="contributors = contributors.filter((_, i) => i !== index)"
          >
            {{ c.name }} ({{ c.role }})
          </v-chip>
        </div>
        <div class="d-flex ga-2 mb-2">
          <v-text-field
            v-model="contributorName"
            label="Name"
            density="compact"
            hide-details
            data-test="contributor-name"
            @keydown.enter.prevent="addContributor"
          />
          <v-select
            v-model="contributorRole"
            :items="roles"
            label="Role"
            density="compact"
            hide-details
            style="max-width: 11rem"
            data-test="contributor-role"
          />
          <v-btn
            :disabled="!contributorName.trim()"
            data-test="contributor-add"
            @click="addContributor"
          >
            Add
          </v-btn>
        </div>
        <v-text-field
          v-model="firstPublished"
          label="First published (optional)"
          hint="Year, 'Month Year', or full date (e.g. 1973, Oct 1973, 1973-10-12)."
          persistent-hint
          class="mb-4"
          data-test="work-first-published"
        />
        <GenrePicker
          v-model="genreIds"
          :options="genreOptions"
          :unavailable="genresUnavailable"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="add-work-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="add-work-save"
          @click="save"
        >
          Save (create new)
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
