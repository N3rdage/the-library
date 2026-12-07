<script setup lang="ts">
import { mdiHelpCircleOutline } from '../theme/icons';

// The help button that sits beside a page or card title, as the Blazor app's
// HelpOutline icon button does. The title names the help it opens, so a
// pointer user sees what it is about; the accessible name stays "Help" unless
// the place needs more.
withDefaults(defineProps<{ title: string; label?: string }>(), { label: 'Help' });
defineEmits<{ click: [] }>();
</script>

<template>
  <v-btn
    :icon="mdiHelpCircleOutline"
    variant="text"
    size="small"
    density="comfortable"
    :aria-label="label"
    :title="title"
    data-test="help"
    @click="$emit('click')"
  />
</template>
