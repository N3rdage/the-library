<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import type { ApiClient } from '../api/client';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import { resizeToJpeg } from '../photos/resizeJpeg';
import { mdiClose } from '../theme/icons';
import {
  batchRow, maxContentsPhotos, readContentsPhotos,
  type BatchRow, type ContentsPhotoLine, type ContentsPhotosReading,
} from './contentsPhotos';

// The From photos part of the Contents dialog: photos of a contents page are
// read by the server, which sorts every line into already on the book, new
// (or an existing work to attach) and works on the book that the page leaves
// out. This part owns the reading and the editing of the lines, and reports
// the rows to save through `plan`; the dialog does the saving.
const props = defineProps<{ bookId: number; client: Pick<ApiClient, 'POST'> }>();
const emit = defineEmits<{ plan: [plan: { rows: BatchRow[]; blocked: boolean }] }>();

interface Row { key: number; line: ContentsPhotoLine; ticked: boolean; title: string; author: string }

const photos = ref<Blob[]>([]);
const reading = ref(false);
const preparing = ref(false);
const error = ref('');
const result = ref<ContentsPhotosReading | null>(null);
const rows = ref<Row[]>([]);
let nextKey = 0;

const room = computed(() => maxContentsPhotos - photos.value.length);
const recorded = computed(() => rows.value.filter((r) => r.line.status === 'OnBook'));
const proposed = computed(() => rows.value.filter((r) => r.line.status !== 'OnBook'));
const showsChapters = computed(() => result.value?.looksLikeChapters === true);

function byline(title: string, author: string | null): string {
  return author ? `${title} by ${author}` : title;
}

function isNew(row: Row): boolean {
  return row.line.status === 'New';
}

function missing(row: Row): boolean {
  return row.ticked && isNew(row) && (row.title.trim() === '' || row.author.trim() === '');
}

const plan = computed(() => {
  const ticked = proposed.value.filter((r) => r.ticked);
  return {
    rows: ticked.map((r) => batchRow(r.line, r.title, r.author)),
    blocked: ticked.some(missing),
  };
});
watch(plan, (p) => emit('plan', p), { immediate: true });

function addPhotos(ready: Blob[]) {
  photos.value = [...photos.value, ...ready.slice(0, room.value)];
  if (ready.length > room.value) error.value = `Up to ${maxContentsPhotos} photos can be read at once.`;
}

async function chose(event: Event) {
  const input = event.target as HTMLInputElement;
  const files = Array.from(input.files ?? []);
  input.value = '';
  error.value = '';
  preparing.value = true;
  try {
    addPhotos(await Promise.all(files.map((file) => resizeToJpeg(file))));
  } catch {
    error.value = 'That photo could not be prepared. Try another one.';
  } finally {
    preparing.value = false;
  }
}

function removePhoto(photo: Blob) {
  photos.value = photos.value.filter((p) => p !== photo);
}

async function read() {
  if (reading.value || photos.value.length === 0) return;
  reading.value = true;
  error.value = '';
  try {
    const outcome = await readContentsPhotos(props.client, props.bookId, photos.value);
    if ('failure' in outcome) {
      // An earlier reading belongs to the photos as they were, so it goes
      // rather than sit beside the error and be saved by mistake.
      result.value = null;
      rows.value = [];
      error.value = outcome.failure;
      return;
    }
    result.value = outcome.found;
    // The author stays as printed: a line with none is left blank for the user.
    rows.value = outcome.found.looksLikeChapters ? [] : outcome.found.lines.map((line) => ({
      key: nextKey++,
      line,
      ticked: line.status !== 'OnBook' && !line.unreadable,
      title: line.title,
      author: line.author ?? '',
    }));
  } finally {
    reading.value = false;
  }
}
</script>

<template>
  <div data-test="contents-photos">
    <p class="text-body-medium text-medium-emphasis mb-4">
      Photograph the contents page, up to {{ maxContentsPhotos }} photos. The lines are
      compared with the works already on this book.
    </p>
    <PhotoSourceButtons
      test-id="contents-photo"
      take-label="Take a photo"
      choose-label="Choose photos"
      multiple
      :disabled="reading || preparing || room === 0"
      :max-captures="room"
      camera-hint="Frame the contents page and press Capture. Press Done when you have them all."
      @change="chose"
      @captured="(blob: Blob) => addPhotos([blob])"
    />
    <div
      v-if="photos.length > 0"
      class="d-flex align-center flex-wrap ga-2 my-3"
    >
      <span data-test="contents-photo-count">{{ photos.length }} of {{ maxContentsPhotos }} photos</span>
      <v-chip
        v-for="(photo, index) in photos"
        :key="index"
        size="small"
        data-test="contents-photo-chip"
      >
        Photo {{ index + 1 }}
        <v-btn
          :icon="mdiClose"
          size="x-small"
          variant="text"
          :aria-label="`Remove photo ${index + 1}`"
          data-test="contents-photo-remove"
          @click="removePhoto(photo)"
        />
      </v-chip>
    </div>
    <div class="mb-4">
      <v-btn
        size="small"
        variant="outlined"
        color="primary"
        :disabled="photos.length === 0"
        :loading="reading"
        data-test="contents-photos-read"
        @click="read"
      >
        Read photos
      </v-btn>
    </div>
    <v-alert
      v-if="error"
      type="error"
      density="compact"
      class="mb-4"
      data-test="contents-photos-error"
    >
      {{ error }}
    </v-alert>

    <template v-if="result">
      <v-alert
        v-if="showsChapters"
        type="info"
        density="compact"
        class="mb-4"
        data-test="contents-chapters"
      >
        This page looks like a list of chapters rather than separate works, so
        nothing is proposed.
      </v-alert>

      <section
        v-if="recorded.length > 0"
        class="mb-4"
        data-test="contents-recorded"
      >
        <h3 class="text-title-medium mb-2">
          Already recorded
        </h3>
        <div
          v-for="row in recorded"
          :key="row.key"
          data-test="contents-recorded-row"
        >
          {{ byline(row.line.title, row.line.author) }}
        </div>
      </section>

      <section
        v-if="proposed.length > 0"
        class="mb-4"
        data-test="contents-new"
      >
        <h3 class="text-title-medium mb-2">
          New
        </h3>
        <div
          v-for="row in proposed"
          :key="row.key"
          class="d-flex align-center flex-wrap ga-2"
          data-test="contents-new-row"
        >
          <v-checkbox
            v-model="row.ticked"
            density="compact"
            hide-details
            :aria-label="`Add ${row.line.title}`"
            data-test="contents-new-tick"
          />
          <template v-if="isNew(row)">
            <v-text-field
              v-model="row.title"
              label="Title"
              variant="outlined"
              density="compact"
              hide-details
              :error="row.ticked && row.title.trim() === ''"
              style="flex: 2 1 12rem"
              data-test="contents-new-title"
            />
            <v-text-field
              v-model="row.author"
              label="Author"
              variant="outlined"
              density="compact"
              hide-details
              :error="row.ticked && row.author.trim() === ''"
              style="flex: 1 1 9rem"
              data-test="contents-new-author"
            />
            <v-chip
              v-if="row.line.unreadable"
              size="small"
              color="warning"
              data-test="contents-unreadable"
            >
              could not read clearly
            </v-chip>
          </template>
          <span
            v-else
            data-test="contents-existing"
          >
            {{ row.line.title }}: attaches your existing work
            {{ byline(row.line.matchedWorkTitle ?? row.line.title, row.line.matchedWorkAuthor) }}
          </span>
        </div>
        <p
          v-if="plan.blocked"
          class="text-body-small text-error mt-2"
          data-test="contents-needs-author"
        >
          Give every ticked new line a title and an author, or untick it.
        </p>
      </section>

      <section
        v-if="result.notOnPage.length > 0"
        data-test="contents-not-on-page"
      >
        <h3 class="text-title-medium mb-2">
          On the book but not on the page
        </h3>
        <div
          v-for="work in result.notOnPage"
          :key="Number(work.id)"
          data-test="contents-not-on-page-row"
        >
          {{ byline(work.title, work.author) }}
        </div>
      </section>
    </template>
  </div>
</template>
