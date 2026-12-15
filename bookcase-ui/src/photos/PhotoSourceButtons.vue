<script setup lang="ts">
import { ref } from 'vue';
import { mdiCamera, mdiImage } from '../theme/icons';

// Two ways to bring in a photo: take one with the camera, or choose an image
// the device already has. One input cannot offer both on Android Chrome:
// `capture` sends it straight to the camera app with no gallery, and without
// `capture` some Android browsers offer no camera at all. So there are two
// inputs, each behind its own button, and both hand their change event on.
// The camera input carries `testId`; the other carries `${testId}-gallery`.
withDefaults(
  defineProps<{
    testId: string;
    takeLabel: string;
    chooseLabel: string;
    multiple?: boolean;
    disabled?: boolean;
  }>(),
  { multiple: false, disabled: false },
);
defineEmits<{ change: [event: Event] }>();

const cameraInput = ref<HTMLInputElement | null>(null);
const galleryInput = ref<HTMLInputElement | null>(null);
</script>

<template>
  <span class="photo-source">
    <input
      ref="cameraInput"
      type="file"
      accept="image/*"
      capture="environment"
      :multiple="multiple"
      hidden
      :data-test="testId"
      @change="$emit('change', $event)"
    >
    <input
      ref="galleryInput"
      type="file"
      accept="image/*"
      :multiple="multiple"
      hidden
      :data-test="`${testId}-gallery`"
      @change="$emit('change', $event)"
    >
    <v-btn
      variant="outlined"
      color="primary"
      :prepend-icon="mdiCamera"
      :disabled="disabled"
      :data-test="`${testId}-take`"
      @click="cameraInput?.click()"
    >
      {{ takeLabel }}
    </v-btn>
    <v-btn
      variant="outlined"
      color="primary"
      :prepend-icon="mdiImage"
      :disabled="disabled"
      :data-test="`${testId}-choose`"
      @click="galleryInput?.click()"
    >
      {{ chooseLabel }}
    </v-btn>
  </span>
</template>

<style scoped>
.photo-source {
  display: inline-flex;
  flex-wrap: wrap;
  gap: 8px;
}
</style>
