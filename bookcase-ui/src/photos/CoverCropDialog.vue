<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import DialogTitle from '../pages/DialogTitle.vue';
import { fullBox, maxStraighten, minFraction, moveBox, resizeBox, type CropBox, type QuarterTurns } from './cropBox';
import { cropToJpeg } from './cropJpeg';
import { flattenToJpeg } from './flattenJpeg';
import { moveCorner, quadFromBox, type Quad } from './quad';

// Crops a chosen cover photo to the part worth keeping, as the Blazor
// CoverPhotoPicker does. The box is held as fractions of the displayed image,
// so it follows the image when the layout resizes. Cancel emits nothing: the
// caller keeps whatever it had before. A caller that already has a box in mind
// (the assistant) passes it, and the turns to apply after cropping. Four
// corners mode flattens a photo taken at an angle instead of cutting a rectangle.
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

interface CornerDrag {
  index: number;
  x: number;
  y: number;
  start: Quad;
  width: number;
  height: number;
}

const url = ref('');
const mode = ref<'rect' | 'corners'>('rect');
const box = ref<CropBox>(fullBox());
const straighten = ref(0);
const quad = ref<Quad>(quadFromBox(fullBox()));
const image = ref<HTMLImageElement | null>(null);
const working = ref(false);
const error = ref('');
let drag: Drag | null = null;
let cornerDrag: CornerDrag | null = null;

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
  straighten.value = 0;
  mode.value = 'rect';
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

// Four corners start where the rectangle's corners are.
watch(mode, (now) => {
  if (now === 'corners') quad.value = quadFromBox(box.value);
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

function pressCorner(event: PointerEvent, index: number) {
  if (!image.value) return;
  const rect = image.value.getBoundingClientRect();
  cornerDrag = {
    index,
    x: event.clientX,
    y: event.clientY,
    start: quad.value,
    width: rect.width,
    height: rect.height,
  };
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  event.preventDefault();
}

function dragCorner(event: PointerEvent) {
  if (!cornerDrag) return;
  const dx = (event.clientX - cornerDrag.x) / cornerDrag.width;
  const dy = (event.clientY - cornerDrag.y) / cornerDrag.height;
  // A refused move keeps the corner where it last was, not where the drag began.
  const next = moveCorner(cornerDrag.start, cornerDrag.index, dx, dy);
  if (next !== cornerDrag.start) quad.value = next;
}

function releaseCorner() {
  cornerDrag = null;
}

async function use() {
  if (!props.source || working.value) return;
  working.value = true;
  error.value = '';
  try {
    const turns = props.quarterTurns ?? 0;
    emit(
      'cropped',
      mode.value === 'corners'
        ? await flattenToJpeg(props.source, quad.value, turns)
        : await cropToJpeg(props.source, box.value, turns, straighten.value),
    );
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
        <v-btn-toggle
          v-model="mode"
          mandatory
          density="compact"
          class="mb-3"
        >
          <v-btn
            value="rect"
            data-test="crop-mode-rect"
          >
            Rectangle
          </v-btn>
          <v-btn
            value="corners"
            data-test="crop-mode-corners"
          >
            Four corners
          </v-btn>
        </v-btn-toggle>
        <p class="text-body-medium mb-4">
          <template v-if="mode === 'corners'">
            Drag each corner onto a corner of the book. The cover is flattened to a rectangle.
          </template>
          <template v-else>
            Drag the box to move it, and its corner to resize it. Only what is inside the box is kept.
          </template>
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
        <div
          v-if="mode === 'rect'"
          class="d-flex align-center mb-2"
        >
          <v-slider
            v-model="straighten"
            label="Straighten"
            :min="-maxStraighten"
            :max="maxStraighten"
            :step="0.5"
            hide-details
            data-test="crop-straighten"
          />
          <span
            class="text-body-medium straighten-value"
            data-test="crop-straighten-value"
          >{{ straighten }}°</span>
          <v-btn
            variant="text"
            size="small"
            :disabled="straighten === 0"
            data-test="crop-straighten-reset"
            @click="straighten = 0"
          >
            Reset
          </v-btn>
        </div>
        <div class="crop-wrap">
          <div
            class="crop-stage"
            :class="{ 'crop-stage--corners': mode === 'corners' }"
          >
            <img
              ref="image"
              :src="url"
              alt="The photo to crop"
              class="crop-image"
              :style="{ transform: `rotate(${mode === 'rect' ? straighten : 0}deg)` }"
              draggable="false"
              data-test="crop-image"
            >
            <template v-if="mode === 'corners'">
              <svg
                class="crop-quad"
                viewBox="0 0 1 1"
                preserveAspectRatio="none"
              >
                <path
                  :d="`M0 0H1V1H0Z M${quad.map((p) => `${p.x} ${p.y}`).join(' L')} Z`"
                  fill="rgb(0 0 0 / 55%)"
                  fill-rule="evenodd"
                />
                <polygon
                  :points="quad.map((p) => `${p.x},${p.y}`).join(' ')"
                  fill="none"
                  stroke="#fff"
                  stroke-width="2"
                  vector-effect="non-scaling-stroke"
                />
              </svg>
              <div
                v-for="(point, index) in quad"
                :key="index"
                class="crop-corner"
                :style="{ left: `${point.x * 100}%`, top: `${point.y * 100}%` }"
                data-test="crop-corner"
                :data-corner="index"
                @pointerdown="pressCorner($event, index)"
                @pointermove="dragCorner"
                @pointerup="releaseCorner"
                @pointercancel="releaseCorner"
              />
            </template>
            <div
              v-else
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

/* The corner handles sit on the image's edge, so they must not be clipped. */
.crop-stage--corners {
  overflow: visible;
}

.crop-image {
  display: block;
  max-width: 100%;
  max-height: 70vh;
}

.straighten-value {
  min-width: 3.5em;
  text-align: right;
}

.crop-quad {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;
}

/* A 44px touch target centred on its point, with a smaller visible circle. */
.crop-corner {
  position: absolute;
  width: 44px;
  height: 44px;
  transform: translate(-50%, -50%);
  cursor: move;
  touch-action: none;
}

.crop-corner::after {
  content: '';
  position: absolute;
  inset: 11px;
  box-sizing: border-box;
  background: #fff;
  border: 2px solid #333;
  border-radius: 50%;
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
