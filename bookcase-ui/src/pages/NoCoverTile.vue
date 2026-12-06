<script setup lang="ts">
import { mdiBookOpenPageVariant } from '../theme/icons';
</script>

<template>
  <div
    class="no-cover-tile d-flex align-center justify-center flex-shrink-0"
    role="img"
    aria-label="No cover"
    data-test="no-cover"
  >
    <v-icon
      :icon="mdiBookOpenPageVariant"
      color="secondary"
      size="40"
    />
  </div>
</template>

<style scoped>
.no-cover-tile {
  width: 96px;
  height: 140px;
  border-radius: 4px;
  background: rgba(var(--v-theme-on-surface), 0.12);
}
</style>
