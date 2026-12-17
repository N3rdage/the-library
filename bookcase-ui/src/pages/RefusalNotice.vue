<script setup lang="ts">
import type { Refusal } from './refusal';

// The refusals beside a Save or Add button, each with a button to its field.
defineProps<{ items: Refusal[]; lead?: string }>();
defineEmits<{ goTo: [target: string | null] }>();
</script>

<template>
  <div
    v-if="items.length > 0"
    class="refusal"
    role="alert"
  >
    <p v-if="lead">
      {{ lead }}
    </p>
    <ul>
      <li
        v-for="(item, index) in items"
        :key="index"
      >
        {{ item.message }}
        <v-btn
          v-if="item.label"
          variant="text"
          size="small"
          data-test="go-to-field"
          @click="$emit('goTo', item.target)"
        >
          Go to {{ item.label }}
        </v-btn>
      </li>
    </ul>
  </div>
</template>

<style scoped>
.refusal {
  margin-bottom: var(--bc-space-16);
  color: rgb(var(--v-theme-error));
}

.refusal ul {
  padding-left: var(--bc-space-16);
}
</style>
