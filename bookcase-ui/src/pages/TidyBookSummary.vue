<script setup lang="ts">
import BookCover from './BookCover.vue';
import { namesLabel, type TidyProposalBook } from './tidy';

// A book as it stands now: cover, title, authors and its works. Beside a
// suggestion on a wide screen, and the title card of a book's group on a phone.
defineProps<{ book: TidyProposalBook }>();
</script>

<template>
  <div
    class="d-flex ga-3"
    data-test="tidy-book"
  >
    <BookCover
      :src="book.coverUrl"
      :width="56"
    />
    <div class="text-body-small">
      <div
        class="text-title-medium"
        data-test="book-title"
      >
        {{ book.title }}
      </div>
      <div
        v-if="book.authors.length"
        class="text-medium-emphasis"
        data-test="book-authors"
      >
        {{ namesLabel(book.authors) }}
      </div>
      <ul
        v-if="book.works.length"
        class="mt-1 pl-4"
        data-test="book-works"
      >
        <li
          v-for="(work, index) in book.works"
          :key="index"
          data-test="book-work"
        >
          {{ work.title }}<span
            v-if="work.authors.length"
            class="text-medium-emphasis"
          > &mdash; {{ namesLabel(work.authors) }}</span>
        </li>
      </ul>
    </div>
  </div>
</template>
