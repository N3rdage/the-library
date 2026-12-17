<script setup lang="ts">
import { ref } from 'vue';
import PhotoSourceButtons from '../photos/PhotoSourceButtons.vue';
import { mdiClose } from '../theme/icons';
import { fieldLabel, maxMessageLength, sourceDetail, sourceLabel, type AssistantSession } from './addBookAssistant';
import { maxPhotos } from './photoLookup';

// The conversation, the photos it reads and the changes it proposes. The sheet
// saves nothing: "Use these" hands the proposals to the page, which puts them in
// the form, and the form's own Save stays the only save.
defineProps<{ session: AssistantSession; photoCount: number }>();
const open = defineModel<boolean>({ required: true });
const emit = defineEmits<{
  send: [message: string];
  use: [];
  restart: [];
  retry: [];
  change: [event: Event];
  captured: [photo: Blob];
}>();

const draft = ref('');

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

        <p
          v-for="(message, index) in session.messages"
          :key="index"
          :class="['sheet__message', `sheet__message--${message.role}`]"
          data-test="assistant-message"
        >
          <strong>{{ message.role === 'you' ? 'You' : 'Assistant' }}:</strong> {{ message.text }}
        </p>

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
            {{ change.value }}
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
          </li>
        </ul>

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
      <v-card-actions class="sheet__actions">
        <v-btn
          v-if="session.proposals.length > 0"
          color="primary"
          variant="flat"
          data-test="assistant-use"
          @click="emit('use')"
        >
          Use these
        </v-btn>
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

.sheet__changes {
  padding-left: var(--bc-space-16);
}

.sheet__field {
  font-weight: 700;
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
