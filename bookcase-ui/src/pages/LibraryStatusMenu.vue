<script setup lang="ts">
import type { components } from '../api/schema';

type BookStatus = components['schemas']['BookStatus'];

const options: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];

// The status chip of a Library row, which opens the menu to change it.
defineProps<{ status: BookStatus; color: string }>();
const emit = defineEmits<{ pick: [status: BookStatus] }>();
</script>

<template>
  <v-menu>
    <template #activator="{ props: activator }">
      <v-chip
        v-bind="activator"
        size="small"
        :color="color"
        data-test="status"
      >
        {{ status }}
      </v-chip>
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
