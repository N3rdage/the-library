<script setup lang="ts">
import { mdiClose } from '../theme/icons';

// The title row of a dialog's card: the title, and a close button that does
// what the dialog's Cancel does. `disabled` is for while the dialog is busy.
defineProps<{ disabled?: boolean }>();
defineEmits<{ close: [] }>();
</script>

<template>
  <v-card-title class="d-flex align-center">
    <span class="flex-grow-1 text-wrap">
      <slot />
    </span>
    <v-btn
      :icon="mdiClose"
      size="small"
      variant="text"
      :disabled="disabled"
      aria-label="Close"
      data-test="dialog-close"
      @click="$emit('close')"
    />
  </v-card-title>
</template>
