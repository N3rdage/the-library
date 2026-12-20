<script setup lang="ts">
import { ref, watch } from 'vue';
import { useDisplay } from 'vuetify';
import DialogTitle from './DialogTitle.vue';
import { kindLabel, type EditionImage } from './editionImages';

// One edition's images, one at a time: full screen on a phone, where a swipe
// turns to the next, and a dialog on a larger screen, where the arrows do.
const props = defineProps<{ images: EditionImage[]; startId: number | null; copyTitles: Record<number, string>; busy?: boolean }>();
const emit = defineEmits<{ useAsCover: [image: EditionImage] }>();
const open = defineModel<boolean>({ required: true });

const { mobile } = useDisplay();
const current = ref(0);

watch(open, (isOpen) => {
  if (isOpen) current.value = Math.max(0, props.images.findIndex((image) => Number(image.id) === props.startId));
}, { immediate: true });

function copyTitle(image: EditionImage): string | undefined {
  return image.copyId == null ? undefined : props.copyTitles[Number(image.copyId)];
}
</script>

<template>
  <v-dialog
    v-model="open"
    :fullscreen="mobile"
    max-width="720"
  >
    <v-card
      data-test="image-viewer"
      class="viewer"
    >
      <DialogTitle @close="open = false">
        Image {{ current + 1 }} of {{ images.length }}
      </DialogTitle>
      <v-window
        v-model="current"
        show-arrows
        class="flex-grow-1"
        data-test="viewer-window"
      >
        <v-window-item
          v-for="image in images"
          :key="image.id"
        >
          <v-img
            :src="image.url"
            :alt="image.caption ?? kindLabel(image.kind)"
            max-height="70vh"
          />
          <div
            class="px-4 py-3"
            data-test="viewer-caption"
          >
            <v-chip
              size="small"
              variant="outlined"
            >
              {{ kindLabel(image.kind) }}
            </v-chip>
            <v-chip
              v-if="copyTitle(image)"
              size="small"
              variant="text"
            >
              {{ copyTitle(image) }}
            </v-chip>
            <p
              v-if="image.caption"
              class="text-body-medium mt-2"
            >
              {{ image.caption }}
            </p>
            <v-btn
              class="mt-2"
              variant="outlined"
              size="small"
              :disabled="busy"
              data-test="viewer-use-as-cover"
              @click="emit('useAsCover', image)"
            >
              Use as cover
            </v-btn>
          </div>
        </v-window-item>
      </v-window>
    </v-card>
  </v-dialog>
</template>

<style scoped>
.viewer {
  display: flex;
  flex-direction: column;
}
</style>
