<script setup lang="ts">
import { computed } from 'vue';
import type { components } from '../api/schema';
import { bookStatusColors } from './bookStatusColors';
import { mdiMenuDown } from '../theme/icons';

type BookStatus = components['schemas']['BookStatus'];

const options: BookStatus[] = ['Unread', 'Reading', 'Read', 'Reference'];

// The status of a Library row: a solid pill button in the status's colour with a
// ▾, as Blazor's MudMenu "READ ▾", which opens the menu to change it.
const props = defineProps<{ status: BookStatus }>();
const emit = defineEmits<{ pick: [status: BookStatus] }>();

// Unread is the neutral grey, as StatusChip draws it.
const color = computed(() => bookStatusColors[props.status]);
const neutral = computed(() => color.value === 'default');
</script>

<template>
  <v-menu>
    <template #activator="{ props: activator }">
      <v-btn
        v-bind="activator"
        variant="flat"
        size="small"
        rounded="pill"
        :color="neutral ? undefined : color"
        :append-icon="mdiMenuDown"
        :class="['library-status', { 'library-status--neutral': neutral }]"
        data-test="status"
      >
        {{ status }}
      </v-btn>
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

<style scoped>
.library-status {
  text-transform: none;
}

.library-status--neutral {
  background-color: rgba(var(--v-theme-on-surface), 0.12);
  color: rgb(var(--v-theme-on-surface));
}
</style>
