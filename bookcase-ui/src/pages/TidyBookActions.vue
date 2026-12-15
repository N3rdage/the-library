<script setup lang="ts">
// Decide all of one book's waiting suggestions: the page asks for confirmation first.
defineProps<{ disabled: boolean }>();
defineEmits<{ accept: []; reject: [] }>();
</script>

<template>
  <div class="d-flex flex-wrap ga-2 mt-2">
    <v-btn
      color="primary"
      size="small"
      :disabled="disabled"
      data-test="book-accept-all"
      @click="$emit('accept')"
    >
      Accept all for this book
    </v-btn>
    <v-btn
      variant="outlined"
      size="small"
      :disabled="disabled"
      data-test="book-reject-all"
      @click="$emit('reject')"
    >
      Reject all for this book
    </v-btn>
  </div>
</template>
