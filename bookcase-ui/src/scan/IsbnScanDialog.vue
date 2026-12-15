<script setup lang="ts">
import { onBeforeUnmount, ref } from 'vue';
import DialogTitle from '../pages/DialogTitle.vue';
import { startScan, type StopScan } from './barcodeScanner';

const emit = defineEmits<{ isbn: [isbn: string]; close: [] }>();

const host = ref<HTMLElement | null>(null);
const problem = ref<string | null>(null);
let stop: StopScan | null = null;
let closed = false;

// The first code read ends the scan: the camera stops before the page hears of it.
async function finish(isbn?: string) {
  if (closed) return;
  closed = true;
  await stop?.();
  stop = null;
  if (isbn) emit('isbn', isbn);
  else emit('close');
}

async function begin() {
  if (!host.value) return;
  try {
    const stopScan = await startScan(host.value, (isbn) => void finish(isbn));
    if (closed) await stopScan();
    else stop = stopScan;
  } catch {
    problem.value = 'The camera could not be opened. Check that this site may use it, or type the ISBN instead.';
  }
}

onBeforeUnmount(() => {
  closed = true;
  void stop?.();
});
</script>

<template>
  <v-dialog
    :model-value="true"
    max-width="500"
    @after-enter="begin"
    @update:model-value="finish()"
  >
    <v-card>
      <DialogTitle @close="finish()">
        Scan the barcode
      </DialogTitle>
      <v-card-text>
        <v-alert
          v-if="problem"
          type="error"
          variant="tonal"
          data-test="scan-problem"
        >
          {{ problem }}
        </v-alert>
        <div
          id="isbn-scan-host"
          ref="host"
          class="bc-camera"
        />
      </v-card-text>
      <v-card-actions>
        <v-btn
          data-test="scan-cancel"
          @click="finish()"
        >
          Cancel
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
