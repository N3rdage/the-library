<script setup lang="ts">
import { computed, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';

type Candidate = components['schemas']['WishlistCandidateResponse'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();
const emit = defineEmits<{ add: [candidate: Candidate] }>();

const invalidIsbn = 'ISBN must be 10 or 13 digits (optional trailing X for ISBN-10).';
const failedSearch = "Search failed — the lookup service didn't respond. Try again, or use Quick add below.";

const advanced = ref(false);
const query = ref('');
const title = ref('');
const author = ref('');
const isbn = ref('');
const searching = ref(false);
const searched = ref(false);
const message = ref('');
const candidates = ref<Candidate[]>([]);

const canSearch = computed(() => advanced.value
  ? [title.value, author.value, isbn.value].some((v) => v.trim())
  : !!query.value.trim());

// The server's ISBN test: letters and digits only, 10 to 13 of them, digits with an X allowed.
function isbnShaped(text: string) {
  const cleaned = text.replace(/[^\p{L}\p{N}]/gu, '');
  return cleaned.length >= 10 && cleaned.length <= 13 && /^[0-9Xx]+$/.test(cleaned);
}

async function search() {
  if (!canSearch.value || searching.value) return;
  message.value = '';
  candidates.value = [];
  const params = advanced.value
    ? { title: title.value.trim(), author: author.value.trim(), isbn: isbn.value.trim() }
    : { q: query.value.trim() };
  if (advanced.value && params.isbn && !isbnShaped(params.isbn)) {
    message.value = invalidIsbn;
    searched.value = true;
    return;
  }
  searching.value = true;
  try {
    const { data, error, response } = await (props.client ?? getApiClient())
      .GET('/api/wishlist/candidates', { params: { query: params } });
    if (data) {
      candidates.value = data;
    } else {
      message.value = (response.status === 400 && problemText(error)) || failedSearch;
    }
  } catch {
    message.value = failedSearch;
  } finally {
    searching.value = false;
    searched.value = true;
  }
}

function clear() {
  query.value = '';
  title.value = '';
  author.value = '';
  isbn.value = '';
  candidates.value = [];
  message.value = '';
  searched.value = false;
}
</script>

<template>
  <v-card
    class="mb-4"
    data-test="search-card"
  >
    <v-card-title class="text-title-large">
      Find a book to add
    </v-card-title>
    <v-card-text>
      <form
        v-if="!advanced"
        class="d-flex ga-2"
        data-test="simple-search"
        @submit.prevent="search"
      >
        <v-text-field
          v-model="query"
          label="ISBN, or title and / or author"
          hide-details
          data-test="query-input"
        />
        <v-btn
          type="submit"
          color="primary"
          :disabled="searching || !canSearch"
          :loading="searching"
          data-test="search"
        >
          Search
        </v-btn>
        <v-btn
          v-if="searched"
          variant="outlined"
          :disabled="searching"
          data-test="clear"
          @click="clear"
        >
          Clear
        </v-btn>
      </form>
      <form
        v-else
        data-test="advanced-search"
        @submit.prevent="search"
      >
        <v-row density="compact">
          <v-col
            cols="12"
            md="5"
          >
            <v-text-field
              v-model="title"
              label="Title"
              hide-details
              data-test="adv-title"
            />
          </v-col>
          <v-col
            cols="12"
            md="4"
          >
            <v-text-field
              v-model="author"
              label="Author"
              hide-details
              data-test="adv-author"
            />
          </v-col>
          <v-col
            cols="12"
            md="3"
          >
            <v-text-field
              v-model="isbn"
              label="ISBN"
              hide-details
              data-test="adv-isbn"
            />
          </v-col>
        </v-row>
        <div class="d-flex ga-2 mt-2">
          <v-btn
            type="submit"
            color="primary"
            :disabled="searching || !canSearch"
            :loading="searching"
            data-test="search"
          >
            Search
          </v-btn>
          <v-btn
            v-if="searched || canSearch"
            variant="outlined"
            :disabled="searching"
            data-test="clear"
            @click="clear"
          >
            Clear
          </v-btn>
        </div>
        <p class="text-body-medium mt-2">
          ISBN wins if filled. Otherwise the typed Title + Author go to Open Library as separate fields — useful when an author's name is also common title words.
        </p>
      </form>

      <div class="mt-2">
        <p
          v-if="!advanced"
          class="text-body-medium"
        >
          Type a 10- or 13-digit ISBN for a precise hit, or words from a title / author for up to ten candidates.
        </p>
        <v-btn
          variant="text"
          size="small"
          data-test="toggle-advanced"
          @click="advanced = !advanced"
        >
          {{ advanced ? 'Hide advanced ▴' : 'Advanced search ▾' }}
        </v-btn>
      </div>

      <v-progress-circular
        v-if="searching"
        indeterminate
        color="primary"
        class="mt-2"
        data-test="searching"
      />
      <v-alert
        v-else-if="message"
        type="warning"
        density="compact"
        class="mt-2"
        data-test="search-message"
      >
        {{ message }}
      </v-alert>
      <p
        v-else-if="searched && !candidates.length"
        class="text-body-medium mt-2"
        data-test="no-matches"
      >
        No matches found. Try a different query, or use Quick add below.
      </p>
      <v-list
        v-else-if="candidates.length"
        class="mt-2"
      >
        <v-list-item
          v-for="(candidate, index) in candidates"
          :key="index"
          data-test="candidate"
        >
          <template #prepend>
            <v-img
              v-if="candidate.coverUrl"
              :src="candidate.coverUrl"
              width="48"
              height="68"
              cover
              class="mr-3"
            />
          </template>
          <v-list-item-title data-test="candidate-title">
            {{ candidate.title ?? '(no title)' }}
          </v-list-item-title>
          <v-list-item-subtitle data-test="candidate-author">
            {{ candidate.author ?? '(no author)' }}
          </v-list-item-subtitle>
          <div class="d-flex flex-wrap ga-1 mt-1">
            <v-chip
              v-for="code in candidate.isbns"
              :key="code"
              size="small"
              variant="outlined"
              data-test="candidate-isbn"
            >
              {{ code }}
            </v-chip>
            <v-chip
              size="small"
              variant="outlined"
              data-test="candidate-source"
            >
              {{ candidate.source }}
            </v-chip>
            <v-chip
              v-if="candidate.ownedBookId != null"
              size="small"
              color="warning"
              :to="{ name: 'book-detail', params: { id: String(candidate.ownedBookId) } }"
              data-test="candidate-owned"
            >
              Already in your library — View
            </v-chip>
            <v-chip
              v-if="candidate.onWishlist"
              size="small"
              color="info"
              data-test="candidate-wishlisted"
            >
              Already on your wishlist
            </v-chip>
          </div>
          <template #append>
            <v-btn
              size="small"
              color="success"
              data-test="candidate-add"
              @click="emit('add', candidate)"
            >
              Add
            </v-btn>
          </template>
        </v-list-item>
      </v-list>
    </v-card-text>
  </v-card>
</template>
