<script setup lang="ts">
import { ref, watch } from 'vue';
import DialogTitle from './DialogTitle.vue';

// Marking a book read can take a rating (starting from the book's own) and
// notes, or neither; the dialog hands both to the page, which makes the one call.
const props = defineProps<{ open: boolean; title: string; initialRating: number }>();
const emit = defineEmits<{ save: [rating: number, notes: string]; cancel: [] }>();

const rating = ref(0);
const notes = ref('');

watch(() => props.open, (open) => {
  if (open) {
    rating.value = props.initialRating;
    notes.value = '';
  }
});
</script>

<template>
  <v-dialog
    :model-value="open"
    max-width="28rem"
    @update:model-value="(open: boolean) => { if (!open) emit('cancel'); }"
  >
    <v-card>
      <DialogTitle @close="emit('cancel')">
        Mark as read: {{ title }}
      </DialogTitle>
      <v-card-text>
        <v-rating
          v-model="rating"
          color="secondary"
          clearable
          data-test="mark-read-rating"
        />
        <v-textarea
          v-model="notes"
          label="Notes"
          rows="3"
          hide-details
          data-test="mark-read-notes"
        />
      </v-card-text>
      <v-card-actions>
        <v-spacer />
        <v-btn
          data-test="mark-read-cancel"
          @click="emit('cancel')"
        >
          Cancel
        </v-btn>
        <v-btn
          color="primary"
          data-test="mark-read-save"
          @click="emit('save', rating, notes)"
        >
          Mark as read
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
