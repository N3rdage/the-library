<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import GenrePicker from './GenrePicker.vue';
import { attachWork, detachWork, type RowFieldErrors, type WorkRow, type WorkSearchResult } from './addBookRules';
import type { GenrePickerOption } from './pickerItems';

const props = defineProps<{
  index: number;
  removable: boolean;
  singleAuthor: boolean;
  singleGenre: boolean;
  genreOptions: GenrePickerOption[];
  genresUnavailable: boolean;
  errors: RowFieldErrors;
  search: (query: string) => Promise<WorkSearchResult[]>;
}>();

const emit = defineEmits<{ remove: [] }>();

const row = defineModel<WorkRow>({ required: true });

const minimumQuery = 2;
const debounceMs = 250;
const suggestions = ref<WorkSearchResult[]>([]);
let timer: ReturnType<typeof setTimeout> | undefined;
let latest = 0;

// One entry point: typing a title offers the works already in the library, and
// free text that matches none is simply a new work.
watch(
  () => (row.value.attachedWorkId === null ? row.value.title.trim() : ''),
  (query) => {
    clearTimeout(timer);
    const thisSearch = ++latest;
    if (query.length < minimumQuery) {
      suggestions.value = [];
      return;
    }
    timer = setTimeout(async () => {
      const found = await props.search(query);
      if (thisSearch === latest) suggestions.value = found;
    }, debounceMs);
  },
);

onBeforeUnmount(() => clearTimeout(timer));

function attach(work: WorkSearchResult) {
  attachWork(row.value, work);
  suggestions.value = [];
}

function suggestionText(work: WorkSearchResult) {
  const year = work.firstPublishedYear == null ? '' : ` (${work.firstPublishedYear})`;
  const count = Number(work.bookCount);
  return `${work.title}${year} by ${work.authorName}, in ${count} ${count === 1 ? 'book' : 'books'}`;
}
</script>

<template>
  <v-card
    variant="outlined"
    class="collection-row"
    data-test="collection-row"
  >
    <v-card-title class="collection-row__head">
      Work {{ index + 1 }}
      <v-btn
        v-if="removable"
        variant="text"
        data-test="remove-row"
        @click="emit('remove')"
      >
        Remove
      </v-btn>
    </v-card-title>
    <v-card-text v-if="row.attachedWorkId !== null">
      <div data-test="attached">
        Existing work: {{ row.title }}<template v-if="row.attachedAuthor">
          by {{ row.attachedAuthor }}
        </template>
      </div>
      <v-btn
        variant="text"
        data-test="detach"
        @click="detachWork(row)"
      >
        Edit as new
      </v-btn>
    </v-card-text>
    <v-card-text v-else>
      <v-text-field
        v-model="row.title"
        label="Title"
        hint="Start typing to find a work already in the library"
        :error-messages="errors.title"
        data-test="row-title"
      />
      <v-list
        v-if="suggestions.length > 0"
        data-test="row-suggestions"
      >
        <v-list-item
          v-for="work in suggestions"
          :key="String(work.id)"
          :title="suggestionText(work)"
          data-test="row-suggestion"
          @click="attach(work)"
        />
      </v-list>
      <v-combobox
        v-if="!singleAuthor"
        v-model="row.authors"
        multiple
        chips
        closable-chips
        label="Authors"
        hint="Type a name and press Enter"
        :error-messages="errors.authors"
        data-test="row-authors"
      />
      <v-text-field
        v-model="row.subtitle"
        label="Subtitle"
        :error-messages="errors.subtitle"
        data-test="row-subtitle"
      />
      <v-text-field
        v-model="row.firstPublished"
        label="First published"
        hint="1973, 1973-10 or 1973-10-12"
        :error-messages="errors.firstPublished"
        data-test="row-first-published"
      />
      <genre-picker
        v-if="!singleGenre"
        v-model="row.genreIds"
        :options="genreOptions"
        :unavailable="genresUnavailable"
        :error="errors.genreIds"
      />
    </v-card-text>
  </v-card>
</template>

<style scoped>
.collection-row {
  margin-bottom: var(--bc-space-16);
}

.collection-row__head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}
</style>
