<script setup lang="ts">
// A per-row action on a list or card (a copy's Edit, Lend or Remove, an
// edition's Edit): a small text button with the icon the Blazor app puts on
// it. On a touch screen it is at least 44px tall, so it can be tapped without
// hitting its neighbour; with a mouse it keeps the small height Blazor uses.
// Attributes the caller adds (data-test, aria-label, disabled, @click) go to
// the button.
withDefaults(defineProps<{ icon: string; color?: string }>(), { color: undefined });
</script>

<template>
  <v-btn
    :prepend-icon="icon"
    :color="color"
    variant="text"
    size="small"
    class="row-action"
  >
    <slot />
  </v-btn>
</template>

<style scoped>
@media (pointer: coarse) {
  .row-action {
    min-height: 44px;
  }
}
</style>
