<script setup lang="ts">
import { ref } from 'vue';
import { mdiCamera, mdiImage } from '../theme/icons';
import InPageCamera from './InPageCamera.vue';

// Two ways to bring in a photo: take one with the camera, or choose an image
// the device already has. Take photo opens a camera inside the page and emits
// each photo as `captured`: a JPEG already within the photo size limit. Choose
// hands on the change event of a file input, whose files still need resizing.
// Where the in-page camera cannot open (no camera API, or permission refused)
// Take photo falls back to the device's camera app through a hidden input with
// `capture`, which hands on its change event like the gallery input. One input
// cannot offer both on Android Chrome: `capture` sends it straight to the
// camera app with no gallery, and without `capture` some Android browsers offer
// no camera at all. The fallback input carries `testId`; the other carries
// `${testId}-gallery`.
const props = withDefaults(
  defineProps<{
    testId: string;
    takeLabel: string;
    chooseLabel: string;
    multiple?: boolean;
    disabled?: boolean;
    // How many photos the camera may take in one go, when the page has room for fewer.
    maxCaptures?: number;
    cameraHint?: string;
  }>(),
  { multiple: false, disabled: false, maxCaptures: Number.POSITIVE_INFINITY, cameraHint: undefined },
);
defineEmits<{ change: [event: Event]; captured: [photo: Blob] }>();

const cameraInput = ref<HTMLInputElement | null>(null);
const galleryInput = ref<HTMLInputElement | null>(null);
const cameraOpen = ref(false);
// Fixed when the camera opens, as the page's room shrinks with each photo taken.
const limit = ref(Number.POSITIVE_INFINITY);

function take() {
  limit.value = props.maxCaptures;
  cameraOpen.value = true;
}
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
    <in-page-camera
      v-model="cameraOpen"
      :multiple="multiple"
      :limit="limit"
      :hint="cameraHint"
      @captured="$emit('captured', $event)"
      @unavailable="cameraInput?.click()"
    />
    <v-btn
      variant="outlined"
      color="primary"
      :prepend-icon="mdiCamera"
      :disabled="disabled"
      :data-test="`${testId}-take`"
      @click="take"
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
