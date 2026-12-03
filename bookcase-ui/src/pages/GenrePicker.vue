<script setup lang="ts">
import { computed } from 'vue';
import { buildGenreItems, type GenrePickerOption } from './pickerItems';

const props = defineProps<{ options: GenrePickerOption[]; unavailable: boolean; error?: string }>();

const genreIds = defineModel<number[]>({ required: true });

const items = computed(() => buildGenreItems(props.options));
</script>

<template>
  <v-autocomplete
    v-model="genreIds"
    :items="items"
    item-title="title"
    item-value="value"
    multiple
    chips
    closable-chips
    label="Genres"
    :disabled="unavailable"
    :error-messages="error"
    :hint="unavailable ? 'The genre list could not be loaded. You can save without genres.' : undefined"
    :persistent-hint="unavailable"
    data-test="genres"
  />
</template>
