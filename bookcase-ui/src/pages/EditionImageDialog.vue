<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import DialogTitle from './DialogTitle.vue';
import { resizeToJpeg } from '../photos/resizeJpeg';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import CoverCropDialog from '../photos/CoverCropDialog.vue';
import {
  kindItems,
  maxCaptionLength,
  relabelEditionImage,
  uploadEditionImage,
  type EditionImage,
  type EditionImageKind,
} from './editionImages';

// Add a photo to an edition's images, or, when `image` is given, change that
// image's kind, caption and copy. As for a cover, a photo is cropped and
// redrawn as a JPEG here because the server takes nothing else. The server is
// the authority on every rule; the caption limit here only keeps Save from a
// sure refusal.
const props = defineProps<{
  editionId: number;
  copies: { value: number; title: string }[];
  image?: EditionImage;
  client?: ApiClient;
}>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{ saved: [] }>();

const photo = ref<{ blob: Blob; url: string } | null>(null);
const cropping = ref(false);
const toCrop = ref<Blob | null>(null);
const saving = ref(false);
const error = ref('');
const kind = ref<EditionImageKind>('Front');
const caption = ref('');
const copyId = ref<number | null>(null);

const isNew = computed(() => props.image === undefined);
const captionError = computed(() => (caption.value.trim().length > maxCaptionLength ? `At most ${maxCaptionLength} characters.` : undefined));
const canSave = computed(() => !saving.value && captionError.value === undefined && (!isNew.value || photo.value !== null));

function forgetPhoto() {
  if (photo.value) URL.revokeObjectURL(photo.value.url);
  photo.value = null;
}

watch(open, (isOpen) => {
  if (!isOpen) return;
  forgetPhoto();
  cropping.value = false;
  error.value = '';
  kind.value = props.image?.kind ?? 'Front';
  caption.value = props.image?.caption ?? '';
  copyId.value = props.image?.copyId == null ? null : Number(props.image.copyId);
}, { immediate: true });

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

async function save() {
  if (!canSave.value) return;
  saving.value = true;
  error.value = '';
  const client = props.client ?? getApiClient();
  const label = { kind: kind.value, caption: caption.value, copyId: copyId.value };
  try {
    const failure = props.image
      ? await relabelEditionImage(client, props.editionId, Number(props.image.id), label)
      : await uploadEditionImage(client, props.editionId, photo.value!.blob, label);
    if (failure) {
      error.value = failure;
    } else {
      open.value = false;
      emit('saved');
    }
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <v-dialog
    v-model="open"
    max-width="480"
    scrollable
    :persistent="saving"
  >
    <v-card data-test="edition-image-dialog">
      <DialogTitle
        :disabled="saving"
        @close="open = false"
      >
        {{ isNew ? 'Add image' : 'Edit image' }}
      </DialogTitle>
      <v-card-text>
        <v-alert
          v-if="error"
          type="error"
          density="compact"
          class="mb-4"
          data-test="image-error"
        >
          {{ error }}
        </v-alert>
        <template v-if="isNew">
          <v-img
            v-if="photo"
            :src="photo.url"
            alt="The chosen image"
            max-height="240"
            class="mb-4"
            data-test="image-preview"
          />
          <photo-source-buttons
            test-id="image-file"
            :take-label="photo ? 'Take a new photo' : 'Take a photo'"
            :choose-label="photo ? 'Choose a different image' : 'Choose an image'"
            :disabled="saving"
            camera-hint="Frame the page or object and press Capture."
            class="d-block mb-4"
            @change="chose"
            @captured="cropPhoto"
          />
        </template>
        <v-select
          v-model="kind"
          :items="kindItems"
          label="Kind"
          data-test="image-kind"
        />
        <v-text-field
          v-model="caption"
          label="Caption"
          :counter="maxCaptionLength"
          :error-messages="captionError"
          data-test="image-caption"
        />
        <v-select
          v-model="copyId"
          :items="copies"
          label="Copy"
          placeholder="None"
          clearable
          hint="Pick a copy when the image shows something only that copy has, such as an inscription."
          persistent-hint
          data-test="image-copy"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          :disabled="saving"
          data-test="image-cancel"
          @click="open = false"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          :disabled="!canSave"
          :loading="saving"
          data-test="image-save"
          @click="save"
        >
          {{ isNew ? 'Add' : 'Save' }}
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
