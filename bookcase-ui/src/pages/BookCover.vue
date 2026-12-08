<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { mdiBookOpenPageVariant } from '../theme/icons';

// A book's cover, or the no-cover placeholder in the same box when there is
// none. Every page that shows a cover uses this, so a missing cover looks the
// same everywhere: a parchment block with the book icon, as Blazor shows it.
//
// The placeholder also stands in for a cover that fails to load, and for one
// only a few pixels across. Providers answer a missing cover with a 1x1 image
// rather than a 404, and the cover mirror re-encodes that pixel as a JPEG,
// which turns its transparency black; stretched to the cover box it showed as
// a black square.
const props = withDefaults(
  defineProps<{
    src: string | null | undefined;
    // The image's alt text; empty when the cover sits beside its title or inside a labelled link.
    alt?: string;
    width: number;
    // Leave out to show the image at its own aspect ratio; the placeholder is then 1.4 times as tall as it is wide.
    height?: number;
  }>(),
  { alt: '', height: undefined },
);

// Below this many pixels on either edge an image is a provider's stand-in, not a cover.
const smallestCoverEdge = 8;

const unusable = ref(false);
watch(() => props.src, () => { unusable.value = false; });

const showImage = computed(() => !!props.src && !unusable.value);
const boxStyle = computed(() => ({
  width: `${props.width}px`,
  height: `${props.height ?? Math.round(props.width * 1.4)}px`,
}));
const imageStyle = computed(() => ({
  width: `${props.width}px`,
  height: props.height === undefined ? 'auto' : `${props.height}px`,
}));
// With no height given the cover keeps its own aspect ratio (see .book-cover--natural).
const naturalHeight = computed(() => props.height === undefined);
const iconSize = computed(() => Math.max(16, Math.min(40, Math.round(props.width / 2.4))));

function loaded(event: Event) {
  const image = event.target as HTMLImageElement;
  if (image.naturalWidth < smallestCoverEdge || image.naturalHeight < smallestCoverEdge) unusable.value = true;
}
</script>

<template>
  <img
    v-if="showImage"
    :src="src ?? undefined"
    :alt="alt"
    :style="imageStyle"
    loading="lazy"
    decoding="async"
    class="book-cover"
    :class="{ 'book-cover--natural': naturalHeight }"
    data-test="cover"
    @load="loaded"
    @error="unusable = true"
  >
  <span
    v-else
    class="book-cover book-cover--none"
    :class="{ 'book-cover--natural': naturalHeight }"
    :style="boxStyle"
    role="img"
    aria-label="No cover"
    data-test="no-cover"
  >
    <v-icon
      :icon="mdiBookOpenPageVariant"
      color="secondary"
      :size="iconSize"
    />
  </span>
</template>

<style scoped>
.book-cover {
  border-radius: var(--bc-radius);
  display: block;
  flex: 0 0 auto;
  object-fit: cover;
}

/* A cover with no fixed height is a flex child that would stretch to its row's
   height by default, cropping it beside a tall text column; it keeps its own
   height instead. Covers with a fixed height keep their row's alignment. */
.book-cover--natural {
  align-self: flex-start;
}

.book-cover--none {
  align-items: center;
  background: var(--bc-color-aged-parchment);
  display: flex;
  justify-content: center;
}
</style>
