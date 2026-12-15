<script setup lang="ts">
import { nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { useDisplay } from 'vuetify';
import { startCamera, type Camera } from './camera';

// A camera shown inside the page: a live preview with a Capture button. Each
// capture is a JPEG within the photo size limit, handed on as a Blob. With
// `multiple` it stays open for several photos in a row (up to `limit`);
// without, it closes after one. `unavailable` means no camera could be opened
// here, so the caller can fall back to the device's own camera app.
const props = withDefaults(
  defineProps<{
    multiple?: boolean;
    limit?: number;
    hint?: string;
  }>(),
  { multiple: false, limit: Number.POSITIVE_INFINITY, hint: 'Frame the photo and press Capture.' },
);
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ captured: [Blob]; unavailable: [] }>();

const { xs } = useDisplay();
const host = ref<HTMLElement | null>(null);
const taken = ref(0);
const capturing = ref(false);
const failed = ref('');
let camera: Camera | null = null;
// Bumped on every open and close, so a camera that finishes starting after the
// dialog has closed (or reopened) is released instead of kept.
let session = 0;

function release() {
  camera?.stop();
  camera = null;
}

async function begin() {
  const mine = ++session;
  taken.value = 0;
  failed.value = '';
  if (!navigator.mediaDevices?.getUserMedia) {
    open.value = false;
    emit('unavailable');
    return;
  }
  await nextTick();
  try {
    if (!host.value) throw new Error('The camera view is not ready.');
    const started = await startCamera(host.value);
    if (mine !== session || !open.value) started.stop();
    else camera = started;
  } catch {
    if (mine !== session) return;
    open.value = false;
    emit('unavailable');
  }
}

watch(
  open,
  (isOpen) => {
    if (isOpen) void begin();
    else {
      session++;
      release();
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  session++;
  release();
});

async function capture() {
  if (!camera || capturing.value) return;
  capturing.value = true;
  failed.value = '';
  try {
    emit('captured', await camera.capture());
    taken.value++;
    if (!props.multiple || taken.value >= props.limit) open.value = false;
  } catch {
    failed.value = 'The photo could not be taken. Try again.';
  } finally {
    capturing.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="560"
    :fullscreen="xs"
    eager
    persistent
  >
    <v-card data-test="camera-dialog">
      <v-card-text>
        <div
          ref="host"
          class="bc-camera in-page-camera__view"
        />
        <p
          class="mt-2"
          data-test="camera-hint"
        >
          {{ hint }}
        </p>
        <p
          v-if="multiple"
          data-test="camera-count"
        >
          {{ taken }} {{ taken === 1 ? 'photo' : 'photos' }} taken
        </p>
        <v-alert
          v-if="failed"
          type="error"
          density="compact"
          class="mt-2"
          data-test="camera-error"
        >
          {{ failed }}
        </v-alert>
      </v-card-text>
      <v-card-actions>
        <v-btn
          data-test="camera-done"
          @click="open = false"
        >
          {{ multiple ? 'Done' : 'Cancel' }}
        </v-btn>
        <v-spacer />
        <v-btn
          color="primary"
          variant="flat"
          :loading="capturing"
          :disabled="capturing"
          data-test="camera-capture"
          @click="capture"
        >
          Capture
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
/* The scanners show a strip, which is enough to find a barcode. A photo keeps
   the whole frame, so the preview shows the whole frame too. */
.in-page-camera__view {
  max-height: none;
}

.in-page-camera__view :deep(video) {
  max-height: 60vh;
  object-fit: contain;
}
</style>
