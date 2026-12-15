<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue';
import { startCamera, type Camera } from '../photos/camera';

defineProps<{ reading: boolean }>();
const emit = defineEmits<{ photo: [Blob]; failed: [string] }>();

const host = ref<HTMLElement | null>(null);
let camera: Camera | null = null;
let unmounted = false;

onMounted(async () => {
  try {
    const started = await startCamera(host.value!);
    if (unmounted) started.stop();
    else camera = started;
  } catch {
    emit('failed', 'The camera could not be opened. Check that this site may use it, or type the ISBN instead.');
  }
});

onBeforeUnmount(() => {
  unmounted = true;
  camera?.stop();
});

async function capture() {
  try {
    emit('photo', await camera!.capture());
  } catch {
    emit('failed', 'Failed to capture the image. Make sure the camera is active.');
  }
}
</script>

<template>
  <div>
    <div
      ref="host"
      class="bc-camera"
    />
    <v-btn
      color="primary"
      variant="flat"
      :loading="reading"
      :disabled="reading"
      class="capture__button"
      data-test="capture"
      @click="capture"
    >
      Capture
    </v-btn>
    <p class="mt-2">
      Frame the printed ISBN number and press Capture.
    </p>
  </div>
</template>

<style scoped>
/* A phone holds the camera in one hand, so Capture spans the width like Scan barcode. */
@media (max-width: 599px) {
  .capture__button {
    width: 100%;
  }
}
</style>
