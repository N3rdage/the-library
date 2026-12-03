<script setup lang="ts">
import CollectionRow from './CollectionRow.vue';
import GenrePicker from './GenrePicker.vue';
import {
  emptyRow,
  setSingleAuthor,
  setSingleGenre,
  type AddBookForm,
  type RowErrors,
  type WorkSearchResult,
} from './addBookRules';
import type { GenrePickerOption } from './pickerItems';

defineProps<{
  genreOptions: GenrePickerOption[];
  genresUnavailable: boolean;
  errors: RowErrors;
  search: (query: string) => Promise<WorkSearchResult[]>;
}>();

const form = defineModel<AddBookForm>({ required: true });

function remove(index: number) {
  form.value.rows.splice(index, 1);
}
</script>

<template>
  <section data-test="collection-rows">
    <h2 class="collection-rows__title">
      Works in this collection
    </h2>
    <v-switch
      :model-value="form.singleAuthor"
      label="Same author(s) for all works"
      data-test="single-author"
      @update:model-value="setSingleAuthor(form, $event === true)"
    />
    <v-combobox
      v-if="form.singleAuthor"
      v-model="form.sharedAuthors"
      multiple
      chips
      closable-chips
      label="Author(s) for all works"
      hint="Type a name and press Enter"
      data-test="shared-authors"
    />
    <v-switch
      :model-value="form.singleGenre"
      label="Same genre(s) for all works"
      data-test="single-genre"
      @update:model-value="setSingleGenre(form, $event === true)"
    />
    <genre-picker
      v-if="form.singleGenre"
      v-model="form.sharedGenreIds"
      :options="genreOptions"
      :unavailable="genresUnavailable"
      data-test="shared-genres"
    />
    <collection-row
      v-for="(row, index) in form.rows"
      :key="row.id"
      v-model="form.rows[index]!"
      :index="index"
      :removable="form.rows.length > 1"
      :single-author="form.singleAuthor"
      :single-genre="form.singleGenre"
      :genre-options="genreOptions"
      :genres-unavailable="genresUnavailable"
      :errors="errors[row.id] ?? {}"
      :search="search"
      @remove="remove(index)"
    />
    <v-btn
      variant="outlined"
      data-test="add-row"
      @click="form.rows.push(emptyRow())"
    >
      Add another work
    </v-btn>
  </section>
</template>

<style scoped>
.collection-rows__title {
  font-size: 1.25rem;
  margin-bottom: var(--bc-space-8);
}
</style>
