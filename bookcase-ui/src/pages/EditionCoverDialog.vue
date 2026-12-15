<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import { resizeToJpeg } from '../photos/resizeJpeg';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import CoverCropDialog from '../photos/CoverCropDialog.vue';
import { uploadEditionCover } from './photoLookup';

// Upload a photo as one edition's cover, as the Blazor EditionCoverUploadDialog
// does: for rare or old editions that have no cover online. The photo is
// cropped and redrawn as a JPEG here because the server takes nothing else.
const props = defineProps<{ editionId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ uploaded: [] }>();

const photo = ref<{ blob: Blob; url: string } | null>(null);
// The resized photo being cropped; the photo kept before stays until a crop is used.
const cropping = ref(false);
const toCrop = ref<Blob | null>(null);
const uploading = ref(false);
const error = ref('');

function forgetPhoto() {
  if (photo.value) URL.revokeObjectURL(photo.value.url);
  photo.value = null;
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  forgetPhoto();
  cropping.value = false;
  error.value = '';
});

onBeforeUnmount(forgetPhoto);

async function chose(event: Event) {
  const field = event.target as HTMLInputElement;
  const file = field.files?.[0];
  field.value = '';
  if (!file) return;
  try {
    cropPhoto(await resizeToJpeg(file));
  } catch {
    error.value = 'That photo could not be prepared. Try another one.';
  }
}

function cropPhoto(ready: Blob) {
  error.value = '';
  toCrop.value = ready;
  cropping.value = true;
}

function cropped(blob: Blob) {
  forgetPhoto();
  photo.value = { blob, url: URL.createObjectURL(blob) };
}

async function upload() {
  if (!photo.value || uploading.value) return;
  uploading.value = true;
  error.value = '';
  try {
    const failure = await uploadEditionCover(props.client ?? getApiClient(), props.editionId, photo.value.blob);
    if (!failure) {
      open.value = false;
      emit('uploaded');
    } else if ('offline' in failure) {
      error.value = 'Could not upload the photo. Check your connection and try again.';
    } else {
      error.value = `Could not upload the photo (${failure.reason}).`;
    }
  } finally {
    uploading.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="460"
    :persistent="uploading"
  >
    <v-card data-test="edition-cover-dialog">
      <DialogTitle
        :disabled="uploading"
        @close="open = false"
      >
        Upload cover photo
      </DialogTitle>
      <v-card-text>
        <p class="text-body-medium mb-4">
          Take a photo of this edition's cover, or choose an image you already have.
        </p>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="cover-error"
        >
          {{ error }}
        </v-alert>
        <v-img
          v-if="photo"
          :src="photo.url"
          alt="The chosen cover photo"
          max-height="280"
          class="mb-4"
          data-test="cover-preview"
        />
        <photo-source-buttons
          test-id="cover-file"
          :take-label="photo ? 'Take a new photo' : 'Take a photo'"
          :choose-label="photo ? 'Choose a different image' : 'Choose an image'"
          :disabled="uploading"
          camera-hint="Frame the cover and press Capture."
          @change="chose"
          @captured="cropPhoto"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="uploading"
          data-test="cover-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!photo || uploading"
          :loading="uploading"
          data-test="cover-upload"
          @click="upload"
        >
          Upload
        </v-btn>
      </v-card-actions>
      <CoverCropDialog
        v-model="cropping"
        :source="toCrop"
        @cropped="cropped"
      />
    </v-card>
  </v-dialog>
</template>
