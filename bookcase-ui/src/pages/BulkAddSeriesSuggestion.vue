<script setup lang="ts">
import { mdiOpenInNew } from '../theme/icons';
import { appHref } from './appLinks';
import { canAcceptSeries, type BulkRow } from './bulkAdd';

defineProps<{ row: BulkRow }>();
defineEmits<{ accept: []; undo: [] }>();
</script>

<template>
  <div
    v-if="row.seriesSuggestion && row.action === 'pending'"
    class="d-flex flex-wrap align-center ga-2"
    data-test="series-suggestion"
  >
    <template v-if="row.acceptedSeries">
      <span class="text-success">
        <strong>&#10003; Series:</strong> {{ row.acceptedSeries.name }}<span v-if="row.acceptedSeries.order"> #{{ row.acceptedSeries.order }}</span>
        <span v-if="row.acceptedSeries.id === null"> (will be created)</span>
      </span>
      <v-btn
        size="small"
        variant="text"
        data-test="undo-series"
        @click="$emit('undo')"
      >
        Undo
      </v-btn>
    </template>
    <template v-else>
      <span class="text-warning">
        <strong>Series:</strong> {{ row.seriesSuggestion.message }}
      </span>
      <v-btn
        v-if="row.seriesSuggestion.seriesId != null"
        size="small"
        variant="text"
        :href="appHref(`series/${row.seriesSuggestion.seriesId}`)"
        target="_blank"
        :append-icon="mdiOpenInNew"
        aria-label="View series, opens in a new tab"
        data-test="view-series"
      >
        View
      </v-btn>
      <v-btn
        v-if="canAcceptSeries(row.seriesSuggestion)"
        size="small"
        variant="flat"
        color="success"
        data-test="accept-series"
        @click="$emit('accept')"
      >
        Accept
      </v-btn>
    </template>
  </div>
</template>
