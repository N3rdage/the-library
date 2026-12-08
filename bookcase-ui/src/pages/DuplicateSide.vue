<script setup lang="ts">
import { computed } from 'vue';
import type { components } from '../api/schema';
import { formatDay, splitWords } from './bookDetailFormat';
import { copyText, editionDetail, editionTitle, plural, type DuplicateSideView, type DuplicateTab } from './duplicates';

type Schemas = components['schemas'];

const props = defineProps<{ tab: DuplicateTab; view: DuplicateSideView }>();

const author = computed(() => props.view as Schemas['DuplicateAuthorView']);
const work = computed(() => props.view as Schemas['DuplicateWorkView']);
const book = computed(() => props.view as Schemas['DuplicateBookView']);
const edition = computed(() => props.view as Schemas['DuplicateEditionView']);
</script>

<template>
  <div
    v-if="tab === 'authors'"
    data-test="side"
  >
    <div class="font-weight-medium mb-1">
      <router-link
        :to="{ name: 'author-detail', params: { id: String(author.id) } }"
        data-test="side-link"
      >
        {{ author.name }}
      </router-link>
    </div>
    <div
      v-if="author.canonicalAuthorId !== null"
      class="text-body-small text-medium-emphasis mb-1"
      data-test="alias"
    >
      alias of {{ author.canonicalName }}
    </div>
    <div class="text-body-small text-medium-emphasis">
      {{ plural(Number(author.workCount), 'work', 'works') }} · id {{ author.id }}
    </div>
  </div>

  <div
    v-else-if="tab === 'works'"
    data-test="side"
  >
    <div class="font-weight-medium mb-1">
      {{ work.title }}
    </div>
    <div
      v-if="work.subtitle?.trim()"
      class="text-body-small text-medium-emphasis font-italic mb-1"
    >
      {{ work.subtitle }}
    </div>
    <div class="text-body-medium mb-1">
      by {{ work.authorName }}
    </div>
    <div class="text-body-small text-medium-emphasis">
      {{ plural(Number(work.bookCount), 'book', 'books') }}
      {{ work.firstPublishedYear !== null ? `· first pub. ${work.firstPublishedYear}` : '' }}
      · id {{ work.id }}
    </div>
  </div>

  <div
    v-else-if="tab === 'books'"
    data-test="side"
  >
    <div class="font-weight-medium mb-1">
      <router-link
        :to="{ name: 'book-detail', params: { id: String(book.id) } }"
        data-test="side-link"
      >
        {{ book.title }}
      </router-link>
    </div>
    <div
      v-if="book.authorName?.trim()"
      class="text-body-medium mb-1"
    >
      by {{ book.authorName }}
    </div>
    <div class="text-body-small text-medium-emphasis">
      {{ plural(Number(book.editionCount), 'edition', 'editions') }} ·
      {{ plural(Number(book.copyCount), 'copy', 'copies') }} ·
      added {{ formatDay(book.dateAdded) }} · id {{ book.id }}
    </div>
    <ul
      v-if="book.editions.length"
      class="text-body-small mt-2 bc-edition-list"
    >
      <li
        v-for="e in book.editions"
        :key="e.id"
        class="pt-1 mt-1"
        data-test="book-edition"
      >
        <div>{{ editionTitle(e) }}</div>
        <div class="text-medium-emphasis">
          {{ editionDetail(e) }}
        </div>
        <div class="text-medium-emphasis">
          {{ copyText(e) }}
        </div>
      </li>
    </ul>
  </div>

  <div
    v-else
    data-test="side"
  >
    <div class="font-weight-medium mb-1">
      <router-link
        :to="{ name: 'book-detail', params: { id: String(edition.bookId) } }"
        data-test="side-link"
      >
        {{ edition.bookTitle }}
      </router-link>
    </div>
    <div class="text-body-medium mb-1">
      {{ splitWords(edition.format) }} · {{ edition.isbn?.trim() ? `ISBN ${edition.isbn}` : 'no ISBN' }}
    </div>
    <div class="text-body-small text-medium-emphasis">
      {{ edition.publisherName ?? 'unknown publisher' }}
      {{ edition.datePrinted ? `· printed ${formatDay(edition.datePrinted)}` : '' }}
      · {{ plural(Number(edition.copyCount), 'copy', 'copies') }} · id {{ edition.id }}
    </div>
  </div>
</template>

<style scoped>
.bc-edition-list {
  list-style: none;
  padding: 0;
}

.bc-edition-list li {
  border-top: 1px solid rgba(var(--v-border-color), var(--v-border-opacity));
}
</style>
