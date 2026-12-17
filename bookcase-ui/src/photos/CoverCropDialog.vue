<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import DialogTitle from '../pages/DialogTitle.vue';
import { fullBox, minFraction, moveBox, resizeBox, type CropBox, type QuarterTurns } from './cropBox';
import { cropToJpeg } from './cropJpeg';

// Crops a chosen cover photo to the part worth keeping, as the Blazor
// CoverPhotoPicker does. The box is held as fractions of the displayed image,
// so it follows the image when the layout resizes. Cancel emits nothing: the
// caller keeps whatever it had before. A caller that already has a box in mind
// (the assistant) passes it, and the turns to apply after cropping.
const props = defineProps<{ source: Blob | null; initialBox?: CropBox; quarterTurns?: QuarterTurns }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ cropped: [blob: Blob] }>();

interface Drag {
  resize: boolean;
  x: number;
  y: number;
  start: CropBox;
  width: number;
  height: number;
}

const url = ref('');
const box = ref<CropBox>(fullBox());
const image = ref<HTMLImageElement | null>(null);
const working = ref(false);
const error = ref('');
let drag: Drag | null = null;

function forgetUrl() {
  if (url.value) URL.revokeObjectURL(url.value);
  url.value = '';
}

// A given box is pulled inside the image and above the smallest size, so a
// careless one cannot start the dialog somewhere the drag could never reach.
function startBox(): CropBox {
  const given = props.initialBox;
  if (!given) return fullBox();
  const w = Math.min(Math.max(given.w, minFraction), 1);
  const h = Math.min(Math.max(given.h, minFraction), 1);
  return {
    x: Math.min(Math.max(given.x, 0), 1 - w),
    y: Math.min(Math.max(given.y, 0), 1 - h),
    w,
    h,
  };
}

function restart() {
  box.value = startBox();
  error.value = '';
}

watch(
  () => props.source,
  (source) => {
    forgetUrl();
    restart();
    if (source) url.value = URL.createObjectURL(source);
  },
  { immediate: true },
);

// Reopening on the same photo starts again from the given box.
watch(open, (isOpen) => {
  if (isOpen) restart();
});

onBeforeUnmount(forgetUrl);

function press(event: PointerEvent) {
  if (!image.value) return;
  const rect = image.value.getBoundingClientRect();
  const target = event.target as HTMLElement;
  drag = {
    resize: target.dataset.test === 'crop-handle',
    x: event.clientX,
    y: event.clientY,
    start: { ...box.value },
    width: rect.width,
    height: rect.height,
  };
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  event.preventDefault();
}

function dragTo(event: PointerEvent) {
  if (!drag) return;
  const dx = (event.clientX - drag.x) / drag.width;
  const dy = (event.clientY - drag.y) / drag.height;
  box.value = drag.resize ? resizeBox(drag.start, dx, dy) : moveBox(drag.start, dx, dy);
}

function release() {
  drag = null;
}

async function use() {
  if (!props.source || working.value) return;
  working.value = true;
  error.value = '';
  try {
    emit('cropped', await cropToJpeg(props.source, box.value, props.quarterTurns ?? 0));
    open.value = false;
  } catch {
    error.value = 'That photo could not be cropped. Try again, or cancel and choose another.';
  } finally {
    working.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="560"
    :persistent="working"
  >
    <v-card data-test="cover-crop-dialog">
      <DialogTitle
        :disabled="working"
        @close="open = false"
      >
        Crop the cover
      </DialogTitle>
      <v-card-text>
        <p class="text-body-medium mb-4">
          Drag the box to move it, and its corner to resize it. Only what is inside the box is kept.
          <template v-if="quarterTurns">
            The crop is turned upright after.
          </template>
        </p>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="crop-error"
        >
          {{ error }}
        </v-alert>
        <div class="crop-wrap">
          <div class="crop-stage">
            <img
              ref="image"
              :src="url"
              alt="The photo to crop"
              class="crop-image"
              draggable="false"
              data-test="crop-image"
            >
            <div
              class="crop-box"
              :style="{
                left: `${box.x * 100}%`,
                top: `${box.y * 100}%`,
                width: `${box.w * 100}%`,
                height: `${box.h * 100}%`,
              }"
              data-test="crop-box"
              @pointerdown="press"
              @pointermove="dragTo"
              @pointerup="release"
              @pointercancel="release"
            >
              <div
                class="crop-handle"
                data-test="crop-handle"
              />
            </div>
          </div>
        </div>
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="working"
          data-test="crop-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!source || working"
          :loading="working"
          data-test="crop-use"
          @click="use"
        >
          Use this crop
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.crop-wrap {
  display: flex;
  justify-content: center;
}

/* The stage is exactly as large as the image, so the box's percentages are the image's. */
.crop-stage {
  position: relative;
  display: inline-block;
  overflow: hidden;
  line-height: 0;
  user-select: none;
}

.crop-image {
  display: block;
  max-width: 100%;
  max-height: 70vh;
}

/* The huge shadow shades everything outside the box; the stage clips it. */
.crop-box {
  position: absolute;
  box-sizing: border-box;
  border: 2px solid #fff;
  box-shadow: 0 0 0 9999px rgb(0 0 0 / 55%);
  cursor: move;
  touch-action: none;
}

.crop-handle {
  position: absolute;
  right: 0;
  bottom: 0;
  width: 28px;
  height: 28px;
  background: #fff;
  border-radius: 4px 0 0;
  cursor: nwse-resize;
  touch-action: none;
}
</style>
