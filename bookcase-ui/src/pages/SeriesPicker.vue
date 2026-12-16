<script setup lang="ts">
import { computed, ref } from 'vue';
import { buildSeriesItems, chosenSeriesItem, type SeriesItem, type SeriesPickerOption } from './pickerItems';

// `hideOrder` drops the "Order in series" box, for a form that places many books at once;
// `unavailableHint` replaces the hint shown when the series list could not be loaded.
defineProps<{
  options: SeriesPickerOption[];
  unavailable: boolean;
  error?: string;
  orderError?: string;
  hideOrder?: boolean;
  unavailableHint?: string;
}>();

const seriesId = defineModel<number | null>('seriesId', { required: true });
const seriesName = defineModel<string>('seriesName', { required: true });
const seriesOrder = defineModel<string>('seriesOrder', { required: true });

const search = ref('');

const chosen = computed(() => chosenSeriesItem(seriesId.value, seriesName.value));

function choose(item: SeriesItem | null) {
  seriesId.value = item?.seriesId ?? null;
  seriesName.value = item?.name ?? '';
  if (!item) seriesOrder.value = '';
}
</script>

<template>
  <div>
    <v-autocomplete
      v-model:search="search"
      :model-value="chosen"
      :items="buildSeriesItems(options, search)"
      item-title="title"
      item-value="key"
      return-object
      no-filter
      clearable
      label="Series"
      :disabled="unavailable"
      :error-messages="error"
      :hint="unavailable ? (unavailableHint ?? 'The series list could not be loaded. You can save without a series.') : 'Pick an existing series, or choose the “Add …” row to create a new one.'"
      persistent-hint
      data-test="series"
      @update:model-value="choose"
    />
    <v-text-field
      v-if="chosen && !hideOrder"
      v-model="seriesOrder"
      label="Order in series"
      hint="Whole number, or '4.5' for an interquel."
      persistent-hint
      :error-messages="orderError"
      data-test="series-order"
    />
  </div>
</template>
