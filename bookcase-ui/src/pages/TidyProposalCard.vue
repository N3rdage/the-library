<script setup lang="ts">
import { confidenceLabel, kindLabels, type TidyProposalRow } from './tidy';

defineProps<{ row: TidyProposalRow; error?: string; disabled: boolean }>();
defineEmits<{ accept: []; reject: [] }>();
</script>

<template>
  <v-card
    variant="outlined"
    class="mb-3"
    data-test="tidy-row"
  >
    <v-card-text>
      <div class="d-flex align-center flex-wrap ga-2 mb-1">
        <h2 class="text-title-large flex-grow-1">
          {{ row.subjectLabel }}
        </h2>
        <v-chip
          size="small"
          variant="outlined"
          data-test="kind"
        >
          {{ kindLabels[row.kind] }}
        </v-chip>
        <v-chip
          size="small"
          variant="outlined"
          data-test="state"
        >
          {{ row.state }}
        </v-chip>
        <v-chip
          size="small"
          variant="outlined"
          data-test="confidence"
        >
          {{ confidenceLabel(row.confidence) }}
        </v-chip>
      </div>
      <v-row>
        <v-col
          cols="12"
          md="6"
        >
          <div class="text-body-small text-medium-emphasis">
            When suggested
          </div>
          <div data-test="current">
            {{ row.currentValue }}
          </div>
        </v-col>
        <v-col
          cols="12"
          md="6"
        >
          <div class="text-body-small text-medium-emphasis">
            Proposed
          </div>
          <div data-test="proposed">
            {{ row.proposedValue }}
          </div>
        </v-col>
      </v-row>
      <p
        class="text-body-medium text-medium-emphasis mt-2"
        data-test="reason"
      >
        {{ row.reason }}
      </p>
      <v-alert
        v-if="error"
        type="error"
        density="compact"
        class="mt-2"
        data-test="row-error"
      >
        {{ error }}
      </v-alert>
      <div
        v-if="row.state === 'Waiting'"
        class="d-flex ga-2 mt-2"
      >
        <v-btn
          color="primary"
          size="small"
          :disabled="disabled"
          data-test="accept"
          @click="$emit('accept')"
        >
          Accept
        </v-btn>
        <v-btn
          variant="outlined"
          size="small"
          :disabled="disabled"
          data-test="reject"
          @click="$emit('reject')"
        >
          Reject
        </v-btn>
      </div>
    </v-card-text>
  </v-card>
</template>
