<script setup lang="ts">
import { computed, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import EditionImageDialog from './EditionImageDialog.vue';
import EditionImageViewer from './EditionImageViewer.vue';
import RowAction from './RowAction.vue';
import { mdiArrowLeft, mdiArrowRight, mdiDeleteOutline, mdiImage, mdiPencil, mdiPlus } from '../theme/icons';
import {
  inOrder,
  kindLabel,
  maxEditionImages,
  movedIds,
  removeEditionImage,
  reorderEditionImages,
  type EditionImage,
  type ImageFailure,
  useEditionImageAsCover,
} from './editionImages';

// An edition's images as a strip of thumbnails that scrolls sideways: tap one
// to see it larger, and use Manage to add, edit, move or remove images. The
// parent reloads the book when `changed` is emitted.
const props = defineProps<{
  editionId: number;
  images: EditionImage[] | null | undefined;
  copies: { value: number; title: string }[];
  // True while the parent reloads after a change, so a move is not worked out from the old order.
  reloading?: boolean;
  client?: ApiClient;
}>();
const emit = defineEmits<{ changed: [] }>();

const ordered = computed(() => inOrder(props.images));
const full = computed(() => ordered.value.length >= maxEditionImages);
const copyTitles = computed(() => Object.fromEntries(props.copies.map((copy) => [copy.value, copy.title])));

const managing = ref(false);
const viewing = ref(false);
const viewedId = ref<number | null>(null);
const adding = ref(false);
const editing = ref(false);
const editedImage = ref<EditionImage | undefined>(undefined);
const removing = ref<EditionImage | null>(null);
const busy = ref(false);
const error = ref('');

function view(image: EditionImage) {
  viewedId.value = Number(image.id);
  viewing.value = true;
}

function edit(image: EditionImage) {
  editedImage.value = image;
  editing.value = true;
}

async function change(work: () => Promise<ImageFailure>) {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  try {
    const failure = await work();
    if (failure) error.value = failure;
    else emit('changed');
  } finally {
    busy.value = false;
  }
}

function move(index: number, step: -1 | 1) {
  return change(() => reorderEditionImages(props.client ?? getApiClient(), props.editionId, movedIds(ordered.value, index, step)));
}

function useAsCover(image: EditionImage) {
  return change(() => useEditionImageAsCover(props.client ?? getApiClient(), props.editionId, Number(image.id)));
}

async function confirmRemove() {
  const image = removing.value;
  if (!image) return;
  await change(() => removeEditionImage(props.client ?? getApiClient(), props.editionId, Number(image.id)));
  removing.value = null;
}
</script>

<template>
  <div
    class="mt-2"
    data-test="edition-images"
  >
    <div class="d-flex flex-wrap align-center ga-2">
      <span
        class="text-body-medium"
        data-test="image-count"
      >Images: {{ ordered.length }} of {{ maxEditionImages }}</span>
      <row-action
        :icon="mdiPlus"
        :disabled="full"
        data-test="add-image"
        @click="adding = true"
      >
        Add image
      </row-action>
      <row-action
        v-if="ordered.length > 0"
        :icon="mdiPencil"
        :aria-pressed="managing"
        data-test="manage-images"
        @click="managing = !managing"
      >
        {{ managing ? 'Done' : 'Manage' }}
      </row-action>
    </div>
    <p
      v-if="full"
      class="text-body-medium text-medium-emphasis"
      data-test="image-limit"
    >
      An edition holds at most {{ maxEditionImages }} images. Remove one to add another.
    </p>
    <v-alert
      v-if="error"
      type="error"
      density="compact"
      class="my-2"
      data-test="images-error"
    >
      {{ error }}
    </v-alert>
    <div
      v-if="ordered.length > 0"
      class="strip"
      data-test="image-strip"
    >
      <div
        v-for="(image, index) in ordered"
        :key="image.id"
        class="strip-item"
        data-test="image-item"
      >
        <button
          type="button"
          class="thumb"
          :aria-label="`View ${image.caption ?? kindLabel(image.kind)}`"
          data-test="image-thumb"
          @click="view(image)"
        >
          <img
            :src="image.url"
            :alt="image.caption ?? kindLabel(image.kind)"
            loading="lazy"
          >
        </button>
        <div class="text-body-small text-center">
          {{ kindLabel(image.kind) }}
        </div>
        <div
          v-if="managing"
          class="d-flex justify-center"
        >
          <v-btn
            :icon="mdiArrowLeft"
            size="small"
            variant="text"
            :disabled="busy || reloading || index === 0"
            aria-label="Move left"
            data-test="image-left"
            @click="move(index, -1)"
          />
          <v-btn
            :icon="mdiArrowRight"
            size="small"
            variant="text"
            :disabled="busy || reloading || index === ordered.length - 1"
            aria-label="Move right"
            data-test="image-right"
            @click="move(index, 1)"
          />
          <v-btn
            :icon="mdiPencil"
            size="small"
            variant="text"
            :disabled="busy"
            aria-label="Edit image"
            data-test="image-edit"
            @click="edit(image)"
          />
          <v-btn
            :icon="mdiImage"
            size="small"
            variant="text"
            :disabled="busy"
            aria-label="Use as cover"
            data-test="image-use-as-cover"
            @click="useAsCover(image)"
          />
          <v-btn
            :icon="mdiDeleteOutline"
            size="small"
            variant="text"
            color="error"
            :disabled="busy"
            aria-label="Remove image"
            data-test="image-remove"
            @click="removing = image"
          />
        </div>
      </div>
    </div>

    <EditionImageViewer
      v-model="viewing"
      :images="ordered"
      :start-id="viewedId"
      :copy-titles="copyTitles"
      :busy="busy"
      @use-as-cover="useAsCover"
    />
    <EditionImageDialog
      v-model="adding"
      :edition-id="editionId"
      :copies="copies"
      :client="client"
      @saved="emit('changed')"
    />
    <EditionImageDialog
      v-if="editedImage"
      :key="editedImage.id"
      v-model="editing"
      :edition-id="editionId"
      :copies="copies"
      :image="editedImage"
      :client="client"
      @saved="emit('changed')"
    />
    <v-dialog
      :model-value="removing !== null"
      max-width="420"
      @update:model-value="removing = null"
    >
      <v-card data-test="remove-image-dialog">
        <DialogTitle @close="removing = null">
          Remove this image?
        </DialogTitle>
        <v-card-text class="text-body-medium">
          The image is taken off this edition. It cannot be undone.
        </v-card-text>
        <v-card-actions>
          <v-spacer />
          <v-btn
            data-test="remove-image-cancel"
            @click="removing = null"
          >
            Cancel
          </v-btn>
          <v-btn
            color="error"
            :loading="busy"
            data-test="remove-image-confirm"
            @click="confirmRemove"
          >
            Remove
          </v-btn>
        </v-card-actions>
      </v-card>
    </v-dialog>
  </div>
</template>

<style scoped>
.strip {
  display: flex;
  flex-wrap: nowrap;
  gap: var(--bc-space-12);
  overflow-x: auto;
  padding-bottom: var(--bc-space-8);
}

.strip-item {
  flex: 0 0 auto;
  width: var(--bc-image-thumb);
}

.thumb {
  display: block;
  width: var(--bc-image-thumb);
  height: var(--bc-image-thumb);
  padding: 0;
  border: 0;
  border-radius: var(--bc-radius);
  overflow: hidden;
  background: var(--bc-color-aged-parchment);
  cursor: pointer;
}

.thumb img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}
</style>
