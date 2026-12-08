<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import { resizeToJpeg } from '../photos/resizeJpeg';
import { uploadEditionCover } from './photoLookup';

// Upload a photo as one edition's cover, as the Blazor EditionCoverUploadDialog
// does: for rare or old editions that have no cover online. The photo is
// redrawn as a JPEG here because the server takes nothing else.
const props = defineProps<{ editionId: number; client?: ApiClient }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ uploaded: [] }>();

const input = ref<HTMLInputElement | null>(null);
const photo = ref<{ blob: Blob; url: string } | null>(null);
const uploading = ref(false);
const error = ref('');

function forgetPhoto() {
  if (photo.value) URL.revokeObjectURL(photo.value.url);
  photo.value = null;
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  forgetPhoto();
  error.value = '';
});

onBeforeUnmount(forgetPhoto);

async function chose(event: Event) {
  const field = event.target as HTMLInputElement;
  const file = field.files?.[0];
  field.value = '';
  if (!file) return;
  error.value = '';
  try {
    const blob = await resizeToJpeg(file);
    forgetPhoto();
    photo.value = { blob, url: URL.createObjectURL(blob) };
  } catch {
    error.value = 'That photo could not be prepared. Try another one.';
  }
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
          Take or choose a photo of this edition's cover. Phones open the rear camera by default.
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
        <input
          ref="input"
          type="file"
          accept="image/*"
          capture="environment"
          hidden
          data-test="cover-file"
          @change="chose"
        >
        <v-img
          v-if="photo"
          :src="photo.url"
          alt="The chosen cover photo"
          max-height="280"
          class="mb-4"
          data-test="cover-preview"
        />
        <v-btn
          variant="outlined"
          color="primary"
          :disabled="uploading"
          data-test="cover-choose"
          @click="input?.click()"
        >
          {{ photo ? 'Choose a different photo' : 'Take or choose a photo' }}
        </v-btn>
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
    </v-card>
  </v-dialog>
</template>
