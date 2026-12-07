<script setup lang="ts">
import type { components } from '../api/schema';
import StatusChip from './StatusChip.vue';
import { bookStatusColors } from './bookStatusColors';

type BookStatus = components['schemas']['BookStatus'];

const options: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];

// The status chip of a Library row, which opens the menu to change it.
defineProps<{ status: BookStatus }>();
const emit = defineEmits<{ pick: [status: BookStatus] }>();
</script>

<template>
  <v-menu>
    <template #activator="{ props: activator }">
      <status-chip
        v-bind="activator"
        :color="bookStatusColors[status]"
        data-test="status"
      >
        {{ status }}
      </status-chip>
    </template>
    <v-list density="compact">
      <v-list-item
        v-for="option in options"
        :key="option"
        :title="option"
        :data-test="`status-option-${option}`"
        @click="emit('pick', option)"
      />
    </v-list>
  </v-menu>
</template>
