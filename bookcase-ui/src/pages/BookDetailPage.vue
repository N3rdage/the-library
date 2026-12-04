<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { mdiOpenInNew } from '../theme/icons';
import { formatDay, isOverdue, ordinalEdition, removalLabel, splitWords } from './bookDetailFormat';

type BookDetail = components['schemas']['BookDetail'];
type SynopsisDetail = components['schemas']['SynopsisDetail'];
type CopyDetail = components['schemas']['CopyDetail'];

// `id` is the route's :id; `client` lets tests stand in for the server.
const props = defineProps<{ id: string; client?: ApiClient }>();

type LoadState = { status: 'loading' } | { status: 'ready'; book: BookDetail } | { status: 'not-found' } | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });
// Today on the phone's own calendar, as yyyy-mm-dd, for the overdue check.
const now = new Date();
const today = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`;

// The server always sends a disposition; a copy without one is owned.
function isOwned(copy: CopyDetail): boolean {
  return (copy.disposition ?? 'Owned') === 'Owned';
}

// Copies are numbered among the owned ones only, so a removed copy leaves no gap.
function ownedNumber(copies: CopyDetail[], copy: CopyDetail): number {
  return copies.filter(isOwned).indexOf(copy) + 1;
}

function singleSubtitle(book: BookDetail): string | null | undefined {
  return book.works.length === 1 ? book.works[0]?.subtitle : null;
}

function seriesLabel(book: BookDetail): string {
  const series = book.series;
  if (!series) return '';
  const kind = series.type === 'Collection' ? 'Collection' : 'Series';
  return series.orderLabel ? `${kind}: ${series.name} (#${series.orderLabel})` : `${kind}: ${series.name}`;
}

function synopsisSource(synopsis: SynopsisDetail): string {
  return synopsis.source === 'None' || synopsis.source === 'Manual' ? '' : `Source: ${splitWords(synopsis.source)}`;
}

async function load() {
  state.value = { status: 'loading' };
  try {
    const client = props.client ?? getApiClient();
    const { data, response } = await client.GET('/api/books/{bookId}', {
      params: { path: { bookId: Number(props.id) } },
    });
    if (data) state.value = { status: 'ready', book: data };
    else if (response.status === 404) state.value = { status: 'not-found' };
    else state.value = { status: 'failed', message: `The server answered ${response.status}.` };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

onMounted(load);
</script>

<template>
  <v-container>
    <div
      v-if="state.status === 'loading'"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>

    <template v-else-if="state.status === 'not-found'">
      <v-alert
        type="warning"
        class="mb-4"
        data-test="not-found"
      >
        No book with ID {{ id }} exists.
      </v-alert>
      <v-btn
        href="/books"
        variant="outlined"
        :append-icon="mdiOpenInNew"
        aria-label="Library (classic, leaves this app)"
        data-test="classic-library"
      >
        Library (classic)
      </v-btn>
    </template>

    <template v-else-if="state.status === 'failed'">
      <v-alert
        type="error"
        class="mb-4"
        data-test="failed"
      >
        {{ state.message }}
      </v-alert>
      <v-btn
        color="primary"
        data-test="retry"
        @click="load"
      >
        Try again
      </v-btn>
    </template>

    <template v-else>
      <v-card class="mb-4">
        <v-card-text class="d-flex ga-4">
          <v-img
            v-if="state.book.coverUrl"
            :src="state.book.coverUrl"
            :alt="`Cover of ${state.book.title}`"
            width="120"
            max-width="120"
            class="flex-grow-0"
            data-test="cover"
          />
          <div class="flex-grow-1">
            <h1
              class="bc-page-title"
              data-test="title"
            >
              {{ state.book.title }}
            </h1>
            <p
              v-if="singleSubtitle(state.book)"
              class="text-subtitle-2"
            >
              {{ singleSubtitle(state.book) }}
            </p>
            <p
              v-if="state.book.series"
              class="text-subtitle-1"
              data-test="series"
            >
              {{ seriesLabel(state.book) }}
            </p>
            <div class="d-flex flex-wrap align-center ga-2 mt-2">
              <v-chip
                color="primary"
                data-test="status"
              >
                {{ state.book.status }}
              </v-chip>
              <v-chip variant="outlined">
                {{ state.book.category === 'Fiction' ? 'Fiction' : 'Non-Fiction' }}
              </v-chip>
              <v-rating
                :model-value="Number(state.book.rating)"
                readonly
                density="compact"
                size="small"
                color="secondary"
                data-test="rating"
              />
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title>Details</v-card-title>
        <v-card-text>
          <div
            v-if="state.book.synopsis"
            class="mb-4"
            data-test="book-synopsis"
          >
            <div
              v-if="state.book.works.some((w) => w.synopsis)"
              class="text-caption text-primary"
            >
              About this book
            </div>
            <p class="text-pre-wrap">
              {{ state.book.synopsis.text }}
            </p>
            <div class="text-caption">
              {{ synopsisSource(state.book.synopsis) }}
            </div>
          </div>
          <div
            v-if="state.book.notes"
            class="mb-4"
            data-test="notes"
          >
            <div class="text-caption text-primary">
              Notes
            </div>
            <p class="text-pre-wrap">
              {{ state.book.notes }}
            </p>
          </div>
          <div
            v-if="state.book.tags.length"
            data-test="tags"
          >
            <div class="text-caption text-primary">
              Tags
            </div>
            <div class="d-flex flex-wrap ga-1 mt-1">
              <v-chip
                v-for="tag in state.book.tags"
                :key="tag.id"
                size="small"
                variant="outlined"
              >
                {{ tag.name }}
              </v-chip>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title>{{ state.book.works.length === 1 ? 'Work' : 'Works in this book' }}</v-card-title>
        <v-card-text>
          <div
            v-for="(work, index) in state.book.works"
            :key="work.id"
            data-test="work"
          >
            <v-divider
              v-if="index > 0"
              class="my-3"
            />
            <div class="text-subtitle-1">
              {{ work.title }}
            </div>
            <div
              v-if="work.subtitle && state.book.works.length > 1"
              class="text-body-2"
            >
              {{ work.subtitle }}
            </div>
            <div class="text-body-2">
              <a
                v-if="work.leadAuthorId"
                :href="`/authors/${work.leadAuthorId}`"
                :aria-label="`${work.authorName} (classic, leaves this app)`"
                data-test="author-link"
              >{{ work.authorName }}<v-icon
                :icon="mdiOpenInNew"
                size="x-small"
              /></a>
              <template v-else>
                {{ work.authorName }}
              </template>
            </div>
            <div
              v-if="work.firstPublishedDisplay"
              class="text-body-2"
            >
              First published: {{ work.firstPublishedDisplay }}
            </div>
            <div
              v-if="work.genres.length"
              class="d-flex flex-wrap ga-1 mt-1"
            >
              <v-chip
                v-for="genre in work.genres"
                :key="genre"
                size="small"
                variant="outlined"
              >
                {{ genre }}
              </v-chip>
            </div>
            <div
              v-if="work.synopsis"
              class="mt-2"
              data-test="work-synopsis"
            >
              <p class="text-pre-wrap">
                {{ work.synopsis.text }}
              </p>
              <div class="text-caption">
                {{ synopsisSource(work.synopsis) }}
              </div>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-card class="mb-4">
        <v-card-title>Editions &amp; copies</v-card-title>
        <v-card-text>
          <p
            v-if="!state.book.editions.length"
            class="text-body-2"
          >
            No editions recorded yet.
          </p>
          <div
            v-for="(edition, index) in state.book.editions"
            :key="edition.id"
            data-test="edition"
          >
            <v-divider
              v-if="index > 0"
              class="my-3"
            />
            <div class="d-flex flex-wrap align-center ga-2">
              <v-chip
                size="small"
                variant="outlined"
              >
                {{ edition.formatDisplay }}
              </v-chip>
              <span
                v-if="edition.editionNumber"
                class="text-body-2"
              >{{ ordinalEdition(Number(edition.editionNumber)) }}</span>
              <span class="text-body-2">{{ edition.isbn ?? 'no ISBN' }}</span>
            </div>
            <div class="d-flex ga-3 mt-2">
              <v-img
                v-if="edition.coverUrl"
                :src="edition.coverUrl"
                alt=""
                width="48"
                max-width="48"
                class="flex-grow-0"
              />
              <div>
                <div
                  v-if="edition.publisher"
                  class="text-body-2"
                >
                  Publisher: {{ edition.publisher }}
                </div>
                <div
                  v-if="edition.datePrintedDisplay"
                  class="text-body-2"
                >
                  Printed: {{ edition.datePrintedDisplay }}
                </div>
                <v-chip
                  v-if="edition.coverUrl && edition.isUserSupplied"
                  size="small"
                  color="info"
                  variant="text"
                >
                  your photo
                </v-chip>
              </div>
            </div>

            <div class="mt-2">
              <template
                v-for="copy in edition.copies"
                :key="copy.id"
              >
                <div
                  v-if="isOwned(copy)"
                  class="mb-2"
                  data-test="copy"
                >
                  <div class="text-body-2">
                    <strong>Copy {{ ownedNumber(edition.copies, copy) }}</strong>
                    <v-chip
                      v-if="copy.label"
                      size="x-small"
                      variant="outlined"
                      class="ml-2"
                    >
                      {{ copy.label }}
                    </v-chip>
                  </div>
                  <div class="text-body-2">
                    {{ splitWords(copy.condition) }}
                  </div>
                  <div
                    v-if="copy.dateAcquired"
                    class="text-caption text-pre-wrap"
                  >
                    Acquired {{ formatDay(copy.dateAcquired) }}
                  </div>
                  <div
                    v-if="copy.notes"
                    class="text-caption text-pre-wrap"
                  >
                    {{ copy.notes }}
                  </div>
                  <div
                    v-if="copy.openLoan"
                    data-test="loan"
                  >
                    <div class="text-body-2">
                      Lent to <strong>{{ copy.openLoan.borrowerName }}</strong> since {{ formatDay(copy.openLoan.lentOn) }}
                    </div>
                    <div
                      v-if="isOverdue(copy.openLoan.dueOn, today)"
                      class="text-caption text-error"
                    >
                      overdue, due {{ formatDay(copy.openLoan.dueOn!) }}
                    </div>
                    <div
                      v-else
                      class="text-caption text-pre-wrap"
                    >
                      {{ copy.openLoan.dueOn ? `due ${formatDay(copy.openLoan.dueOn)}` : 'no return date' }}
                    </div>
                  </div>
                </div>
              </template>
            </div>

            <div
              v-if="edition.copies.some((c) => !isOwned(c))"
              class="mt-2"
              data-test="removed-copies"
            >
              <div class="text-caption text-primary">
                Removed copies
              </div>
              <template
                v-for="copy in edition.copies"
                :key="copy.id"
              >
                <div
                  v-if="!isOwned(copy)"
                  class="mb-2"
                  data-test="removed-copy"
                >
                  <div class="text-body-2">
                    {{ splitWords(copy.condition) }}<template v-if="copy.label">
                      ({{ copy.label }})
                    </template>
                  </div>
                  <div class="text-body-2 text-warning">
                    Removed: {{ removalLabel(copy.disposition ?? 'Owned', copy.removedOn) }}
                  </div>
                  <div
                    v-if="copy.removalNote"
                    class="text-caption text-pre-wrap"
                  >
                    {{ copy.removalNote }}
                  </div>
                </div>
              </template>
            </div>
          </div>
        </v-card-text>
      </v-card>

      <v-btn
        href="/books"
        variant="text"
        :append-icon="mdiOpenInNew"
        aria-label="Library (classic, leaves this app)"
        data-test="classic-library"
      >
        Library (classic)
      </v-btn>
    </template>
  </v-container>
</template>
