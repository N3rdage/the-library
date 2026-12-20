<script setup lang="ts">
import { kindItems, maxEditionImages, type EditionImageKind } from './editionImages';
import type { KeptPhoto } from './keptPhotos';

// Which of the lookup photos to keep as images of the edition being added, and
// of what kind. Nothing is kept unless it is ticked.
// The page owns the thumbnails' object URLs, which it shares with its staged-photo list.
defineProps<{ thumbnails: { blob: Blob; url: string }[]; disabled: boolean }>();
const kept = defineModel<KeptPhoto[]>({ required: true });

const defaultKind: EditionImageKind = 'Front';

const keptOf = (blob: Blob) => kept.value.find((one) => one.photo === blob);

function keep(blob: Blob, ticked: boolean | null) {
  kept.value = ticked
    ? [...kept.value, { photo: blob, kind: defaultKind }]
    : kept.value.filter((one) => one.photo !== blob);
}

function setKind(blob: Blob, kind: EditionImageKind) {
  kept.value = kept.value.map((one) => (one.photo === blob ? { ...one, kind } : one));
}
</script>

<template>
  <div
    class="keep"
    data-test="keep-photos"
  >
    <div
      v-for="(thumbnail, index) in thumbnails"
      :key="thumbnail.url"
      class="keep__photo"
      data-test="keep-photo"
    >
      <v-img
        :src="thumbnail.url"
        :alt="`Photo ${index + 1}`"
        height="72"
        width="54"
      />
      <v-checkbox
        :model-value="keptOf(thumbnail.blob) !== undefined"
        label="Keep as an image of this edition"
        density="compact"
        hide-details
        :disabled="disabled || (keptOf(thumbnail.blob) === undefined && kept.length >= maxEditionImages)"
        data-test="keep-photo-tick"
        @update:model-value="(ticked) => keep(thumbnail.blob, ticked)"
      />
      <v-select
        v-if="keptOf(thumbnail.blob)"
        :model-value="keptOf(thumbnail.blob)?.kind"
        :items="kindItems"
        label="Kind"
        density="compact"
        hide-details
        :disabled="disabled"
        data-test="keep-photo-kind"
        @update:model-value="(kind: EditionImageKind) => setKind(thumbnail.blob, kind)"
      />
    </div>
  </div>
</template>

<style scoped>
.keep {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-16);
  margin-bottom: var(--bc-space-16);
}

.keep__photo {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: var(--bc-space-4);
  width: 200px;
}
</style>
