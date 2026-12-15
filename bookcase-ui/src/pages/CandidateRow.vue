<script setup lang="ts">
import { computed } from 'vue';
import { candidateDetails } from './candidateDetails';
import type { BookSearchCandidate } from './lookupMapping';

const props = defineProps<{ candidate: BookSearchCandidate; open: boolean }>();
defineEmits<{ toggle: []; use: [] }>();

const shown = computed(() => candidateDetails(props.candidate));
</script>

<template>
  <v-list-item
    class="text-wrap"
    data-test="candidate"
    :aria-expanded="open"
    @click="$emit('toggle')"
  >
    <template
      v-if="candidate.coverUrl"
      #prepend
    >
      <v-avatar
        rounded="0"
        :image="candidate.coverUrl"
      />
    </template>
    <div class="text-body-large">
      {{ candidate.title ?? 'Untitled' }}
    </div>
    <div
      v-if="shown.summary"
      class="text-body-medium text-medium-emphasis"
      data-test="candidate-summary"
    >
      {{ shown.summary }}
    </div>
    <div
      v-if="open"
      data-test="candidate-details"
    >
      <dl class="text-body-medium mt-2">
        <div
          v-for="detail in shown.details"
          :key="detail.label"
        >
          <dt class="d-inline font-weight-medium">
            {{ detail.label }}:
          </dt>
          <dd class="d-inline ms-1">
            {{ detail.value }}
          </dd>
        </div>
      </dl>
      <v-btn
        class="mt-2"
        color="primary"
        data-test="use-candidate"
        @click.stop="$emit('use')"
      >
        Use this book
      </v-btn>
    </div>
  </v-list-item>
</template>
