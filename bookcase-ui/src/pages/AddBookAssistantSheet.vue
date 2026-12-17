<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';
import type { CropBox, QuarterTurns } from '../photos/cropBox';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import { mdiClose } from '../theme/icons';
import {
  coverHost,
  cropProposed,
  cropSource,
  fieldLabel,
  maxMessageLength,
  proposalValue,
  replyBlocks,
  setSummary,
  sourceDetail,
  sourceLabel,
  type AssistantSession,
} from './addBookAssistant';
import { maxPhotos } from './photoLookup';

// The conversation, the photos it reads and the changes it proposes. The sheet
// saves nothing: "Use these" hands the proposals to the page, which puts them in
// the form, a yes to a cover or a crop hands it to the page's cover section, and
// the form's own Save stays the only save.
const props = defineProps<{ session: AssistantSession; photoCount: number }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{
  send: [message: string];
  use: [];
  dismiss: [field: string];
  dismissAll: [];
  useCover: [];
  dropCover: [];
  useCrop: [cropped: Blob];
  adjustCrop: [photo: Blob, box: CropBox, quarterTurns: QuarterTurns];
  dropCrop: [];
  openSet: [];
  dropSet: [];
  restart: [];
  retry: [];
  change: [event: Event];
  captured: [photo: Blob];
}>();

const draft = ref('');

// Anything the assistant has proposed that has not been used, dismissed or replaced.
const waiting = computed(
  () => props.session.proposals.length > 0 || props.session.cover !== null || props.session.crop !== null || props.session.set !== null,
);

// The crop's preview, made in the browser from the conversation's photo. A
// later offer replaces it. While it is made, or when it cannot be, the offer
// says so, so the waiting area never shows a heading with nothing under it.
type CropPreview =
  | { state: 'making' }
  | { state: 'gone' }
  | { state: 'failed' }
  | { state: 'ready'; blob: Blob; url: string };

const cropped = shallowRef<CropPreview | null>(null);
let latestCrop = 0;

function dropPreview() {
  if (cropped.value?.state === 'ready') URL.revokeObjectURL(cropped.value.url);
  cropped.value = null;
}

watch(
  () => props.session.crop,
  async (crop) => {
    const run = ++latestCrop;
    dropPreview();
    if (!crop) return;
    if (!cropSource(props.session, crop)) {
      cropped.value = { state: 'gone' };
      return;
    }
    cropped.value = { state: 'making' };
    const blob = await cropProposed(props.session, crop).catch(() => null);
    if (run !== latestCrop) return;
    cropped.value = blob ? { state: 'ready', blob, url: URL.createObjectURL(blob) } : { state: 'failed' };
  },
  { immediate: true },
);

function adjustCrop() {
  const crop = props.session.crop;
  const source = crop && cropSource(props.session, crop);
  if (source) emit('adjustCrop', source.photo, source.box, source.quarterTurns);
}

onBeforeUnmount(dropPreview);

function send() {
  const message = draft.value;
  draft.value = '';
  emit('send', message);
}
</script>

<template>
  <v-bottom-sheet
    v-model="open"
    scrollable
  >
    <v-card data-test="assistant-sheet">
      <v-card-title class="d-flex align-center">
        <h2 class="bc-section-title flex-grow-1">
          Ask the assistant
        </h2>
        <v-btn
          :icon="mdiClose"
          variant="text"
          aria-label="Close"
          data-test="assistant-close"
          @click="open = false"
        />
      </v-card-title>
      <v-card-text>
        <div class="sheet__photos">
          <photo-source-buttons
            test-id="assistant-photos"
            take-label="Take a photo"
            choose-label="Choose photos"
            multiple
            :disabled="session.sending || photoCount >= maxPhotos"
            :max-captures="maxPhotos - photoCount"
            @change="emit('change', $event)"
            @captured="emit('captured', $event)"
          />
          <span data-test="assistant-photo-count">{{ photoCount }} of {{ maxPhotos }} photos</span>
        </div>

        <div
          v-for="(message, index) in session.messages"
          :key="index"
          :class="['sheet__message', `sheet__message--${message.role}`]"
          data-test="assistant-message"
        >
          <strong>{{ message.role === 'you' ? 'You' : 'Assistant' }}:</strong>
          <template v-if="message.role === 'you'">
            {{ message.text }}
          </template>
          <template v-else>
            <template
              v-for="(block, blockIndex) in replyBlocks(message.text)"
              :key="blockIndex"
            >
              <ul
                v-if="block.kind === 'list'"
                class="sheet__reply-list"
              >
                <li
                  v-for="(item, itemIndex) in block.items"
                  :key="itemIndex"
                >
                  <template
                    v-for="(span, spanIndex) in item"
                    :key="spanIndex"
                  >
                    <strong v-if="span.bold">{{ span.text }}</strong>
                    <template v-else>
                      {{ span.text }}
                    </template>
                  </template>
                </li>
              </ul>
              <p
                v-else
                class="sheet__reply-para"
              >
                <template
                  v-for="(span, spanIndex) in block.spans"
                  :key="spanIndex"
                >
                  <strong v-if="span.bold">{{ span.text }}</strong>
                  <template v-else>
                    {{ span.text }}
                  </template>
                </template>
              </p>
            </template>
          </template>
        </div>

        <v-alert
          v-if="session.problem"
          :type="session.problem.kind === 'rate' ? 'warning' : 'error'"
          class="mt-2"
          data-test="assistant-problem"
        >
          {{ session.problem.text }}
          <template #append>
            <v-btn
              v-if="session.problem.kind === 'expired'"
              variant="text"
              data-test="assistant-restart"
              @click="emit('restart')"
            >
              Start a new conversation
            </v-btn>
            <v-btn
              v-else-if="session.unsent !== null"
              variant="text"
              data-test="assistant-retry"
              @click="emit('retry')"
            >
              Retry
            </v-btn>
          </template>
        </v-alert>
      </v-card-text>

      <div
        v-if="waiting"
        class="sheet__waiting"
        data-test="assistant-waiting"
      >
        <h3 class="sheet__waiting-title">
          Waiting for you
        </h3>

        <ul
          v-if="session.proposals.length > 0"
          class="sheet__changes"
          data-test="assistant-changes"
        >
          <li
            v-for="change in session.proposals"
            :key="change.field"
            data-test="assistant-change"
          >
            <span class="sheet__field">{{ fieldLabel(change.field) }}:</span>
            {{ proposalValue(change) }}
            <v-menu>
              <template #activator="{ props: activator }">
                <v-chip
                  v-bind="activator"
                  size="small"
                  data-test="assistant-source"
                >
                  {{ sourceLabel(change) }}
                </v-chip>
              </template>
              <v-card>
                <v-card-text data-test="assistant-source-detail">
                  {{ sourceDetail(change) }}
                </v-card-text>
              </v-card>
            </v-menu>
            <v-btn
              :icon="mdiClose"
              size="x-small"
              variant="text"
              :aria-label="`Dismiss ${fieldLabel(change.field)}`"
              data-test="assistant-dismiss"
              @click="emit('dismiss', change.field)"
            />
          </li>
        </ul>

        <div
          v-if="session.proposals.length > 0"
          class="sheet__bulk"
        >
          <v-btn
            color="primary"
            variant="flat"
            data-test="assistant-use"
            @click="emit('use')"
          >
            Use these
          </v-btn>
          <v-btn
            variant="text"
            data-test="assistant-dismiss-all"
            @click="emit('dismissAll')"
          >
            Dismiss all
          </v-btn>
        </div>

        <div
          v-if="session.cover"
          class="sheet__offer"
          data-test="assistant-cover"
        >
          <img
            :src="session.cover.url"
            alt="Cover the assistant found"
          >
          <span>A cover from <span data-test="assistant-cover-host">{{ coverHost(session.cover) }}</span>. Use it?</span>
          <v-btn
            variant="text"
            color="primary"
            data-test="assistant-cover-yes"
            @click="emit('useCover')"
          >
            Yes
          </v-btn>
          <v-btn
            variant="text"
            data-test="assistant-cover-no"
            @click="emit('dropCover')"
          >
            No
          </v-btn>
        </div>

        <div
          v-if="session.crop && cropped"
          class="sheet__offer"
          data-test="assistant-crop"
        >
          <template v-if="cropped.state === 'ready'">
            <img
              :src="cropped.url"
              alt="Crop of your photo"
            >
            <span>This crop of photo {{ session.crop.photo }} as the cover photo?</span>
            <v-btn
              variant="text"
              color="primary"
              data-test="assistant-crop-yes"
              @click="emit('useCrop', cropped.blob)"
            >
              Yes
            </v-btn>
          </template>
          <span
            v-else-if="cropped.state === 'making'"
            data-test="assistant-crop-making"
          >Making the preview…</span>
          <span
            v-else-if="cropped.state === 'gone'"
            data-test="assistant-crop-gone"
          >Photo {{ session.crop.photo }} is no longer here (photos are kept only until the page reloads), so this crop cannot be shown.</span>
          <span
            v-else
            data-test="assistant-crop-failed"
          >This crop could not be made.</span>
          <v-btn
            v-if="cropped.state === 'ready' || cropped.state === 'failed'"
            variant="text"
            data-test="assistant-crop-adjust"
            @click="adjustCrop"
          >
            Adjust by hand
          </v-btn>
          <v-btn
            variant="text"
            data-test="assistant-crop-no"
            @click="emit('dropCrop')"
          >
            No
          </v-btn>
        </div>

        <div
          v-if="session.set"
          class="sheet__offer"
          data-test="assistant-set"
        >
          <span>
            <span data-test="assistant-set-summary">{{ setSummary(session.set) }}</span>,
            from <span data-test="assistant-set-source">{{ sourceLabel(session.set) }}</span>.
            Add them as a set? Nothing is saved until you save there.
          </span>
          <v-btn
            variant="text"
            color="primary"
            data-test="assistant-set-open"
            @click="emit('openSet')"
          >
            Open Add a set
          </v-btn>
          <v-btn
            variant="text"
            data-test="assistant-set-no"
            @click="emit('dropSet')"
          >
            No
          </v-btn>
        </div>
      </div>

      <v-card-actions class="sheet__actions">
        <v-btn
          v-if="session.messages.length > 0"
          variant="text"
          data-test="assistant-new"
          @click="emit('restart')"
        >
          New conversation
        </v-btn>
        <v-textarea
          v-model="draft"
          label="Tell the assistant about the book"
          rows="1"
          auto-grow
          hide-details
          :counter="maxMessageLength"
          :maxlength="maxMessageLength"
          data-test="assistant-input"
        />
        <v-btn
          color="primary"
          variant="outlined"
          :loading="session.sending"
          :disabled="draft.trim() === ''"
          data-test="assistant-send"
          @click="send"
        >
          Send
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-bottom-sheet>
</template>

<style scoped>
.sheet__photos {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-12);
}

.sheet__message {
  margin-bottom: var(--bc-space-8);
  overflow-wrap: anywhere;
}

.sheet__reply-list {
  padding-left: var(--bc-space-16);
}

/* Pinned between the scrolling conversation and the input, so what is waiting
   (and Use these) is in view without scrolling. */
.sheet__waiting {
  flex: 0 0 auto;
  max-height: 40vh;
  overflow-y: auto;
  padding: var(--bc-space-8) var(--bc-space-16);
  border-top: 1px solid rgba(var(--v-border-color), var(--v-border-opacity));
}

.sheet__waiting-title {
  font-size: 1rem;
  margin-bottom: var(--bc-space-8);
}

.sheet__bulk {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-8);
}

.sheet__changes {
  padding-left: var(--bc-space-16);
  margin-bottom: var(--bc-space-8);
}

.sheet__field {
  font-weight: 700;
}

.sheet__offer {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-8);
}

.sheet__offer img {
  max-width: 96px;
  max-height: 144px;
  object-fit: contain;
}

.sheet__actions {
  flex-wrap: wrap;
  align-items: flex-end;
  gap: var(--bc-space-8);
}

.sheet__actions :deep(.v-textarea) {
  flex: 1 1 240px;
}
</style>
