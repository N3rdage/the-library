<script setup lang="ts">
import { ref, watch } from 'vue';

// Marking a book read takes a rating (1 to 5) and, optionally, notes; the
// dialog hands both to the page, which makes the one call.
const props = defineProps<{ open: boolean; title: string }>();
const emit = defineEmits<{ save: [rating: number, notes: string]; cancel: [] }>();

const rating = ref(0);
const notes = ref('');

watch(() => props.open, (open) => {
  if (open) {
    rating.value = 0;
    notes.value = '';
  }
});
</script>

<template>
  <v-dialog
    :model-value="open"
    max-width="28rem"
    @update:model-value="emit('cancel')"
  >
    <v-card :title="`Mark as read: ${title}`">
      <v-card-text>
        <v-rating
          v-model="rating"
          color="secondary"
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
          :disabled="rating < 1"
          data-test="mark-read-save"
          @click="emit('save', rating, notes)"
        >
          Mark as read
        </v-btn>
      </v-card-actions>
    </v-card>
  </v-dialog>
</template>
