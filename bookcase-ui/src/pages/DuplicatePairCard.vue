<script setup lang="ts">
import { computed } from 'vue';
import DuplicateSide from './DuplicateSide.vue';
import { formatDay } from './bookDetailFormat';
import BookPairActions from './BookPairActions.vue';
import type { ApiClient } from '../api/client';
import type { BookPairResult, DuplicateBookSide, DuplicatePair, DuplicateTab, TabSpec } from './duplicates';

const props = defineProps<{
  tab: DuplicateTab;
  spec: TabSpec;
  pair: DuplicatePair;
  busy: boolean;
  client?: ApiClient;
}>();

defineEmits<{ dismiss: []; unignore: []; resolved: [result: BookPairResult] }>();

const mergeTo = computed(() =>
  `/duplicates/merge/${props.spec.type.toLowerCase()}/${props.pair.lower.id}/${props.pair.higher.id}`);
</script>

<template>
  <v-card
    variant="outlined"
    class="mb-3"
    data-test="pair"
  >
    <v-card-subtitle
      class="pt-3"
      data-test="reason"
    >
      {{ pair.matchReason }}{{ pair.dismissed ? ` — dismissed ${formatDay(pair.dismissed.dismissedAt)}` : '' }}
    </v-card-subtitle>
    <v-card-text>
      <v-row>
        <v-col
          cols="12"
          md="6"
        >
          <DuplicateSide
            :tab="tab"
            :view="pair.lower"
          />
        </v-col>
        <v-col
          cols="12"
          md="6"
        >
          <DuplicateSide
            :tab="tab"
            :view="pair.higher"
          />
        </v-col>
      </v-row>
    </v-card-text>
    <v-card-actions class="justify-end">
      <v-btn
        v-if="pair.dismissed"
        variant="outlined"
        color="primary"
        size="small"
        :disabled="busy"
        data-test="unignore"
        @click="$emit('unignore')"
      >
        Un-ignore
      </v-btn>
      <template v-else>
        <BookPairActions
          v-if="tab === 'books'"
          :lower="pair.lower as DuplicateBookSide"
          :higher="pair.higher as DuplicateBookSide"
          :client="client"
          @done="$emit('resolved', $event)"
        />
        <v-btn
          v-else
          :to="mergeTo"
          variant="text"
          color="primary"
          size="small"
          data-test="merge-link"
        >
          Merge →
        </v-btn>
        <v-btn
          v-if="tab !== 'books'"
          variant="outlined"
          size="small"
          :disabled="busy"
          data-test="dismiss"
          @click="$emit('dismiss')"
        >
          Dismiss
        </v-btn>
      </template>
    </v-card-actions>
  </v-card>
</template>
