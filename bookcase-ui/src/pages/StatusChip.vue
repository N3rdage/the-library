<script setup lang="ts">
import { computed } from 'vue';

// A status chip (a book's status, a Bulk add row's lookup state, "No genres"),
// solid in its colour as MudBlazor's filled chips are in the Blazor app.
// 'default' is the neutral grey chip, MudBlazor's Color.Default. An outlined
// chip is a status not chosen, as on Book detail, and carries no colour.
const props = withDefaults(defineProps<{ color?: string; size?: string; outlined?: boolean }>(), {
  color: 'default',
  size: 'small',
  outlined: false,
});

const neutral = computed(() => props.outlined || props.color === 'default');
</script>

<template>
  <v-chip
    :variant="outlined ? 'outlined' : 'flat'"
    :size="size"
    :color="neutral ? undefined : color"
    :class="{ 'status-chip--neutral': neutral && !outlined }"
  >
    <slot />
  </v-chip>
</template>

<style scoped>
.status-chip--neutral {
  background-color: rgba(var(--v-theme-on-surface), 0.12);
  color: rgb(var(--v-theme-on-surface));
}
</style>
