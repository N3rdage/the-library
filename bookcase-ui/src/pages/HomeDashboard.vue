<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { barPercent } from './homeDashboard';

type Dashboard = components['schemas']['HomeDashboard'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready'; dashboard: Dashboard }
  | { status: 'failed'; message: string };

const state = ref<LoadState>({ status: 'loading' });

const authorMax = computed(() =>
  state.value.status === 'ready' ? Math.max(0, ...state.value.dashboard.topAuthors.map((a) => Number(a.count))) : 0);
const genreMax = computed(() =>
  state.value.status === 'ready' ? Math.max(0, ...state.value.dashboard.topGenres.map((g) => Number(g.count))) : 0);

async function load() {
  try {
    const { data, response } = await (props.client ?? getApiClient()).GET('/api/home/dashboard');
    state.value = data
      ? { status: 'ready', dashboard: data }
      : { status: 'failed', message: `The server answered ${response.status}.` };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

onMounted(load);
</script>

<template>
  <section
    class="dash"
    aria-label="Your library at a glance"
  >
    <p
      v-if="state.status === 'loading'"
      data-test="dashboard-loading"
    >
      <v-progress-circular
        indeterminate
        size="18"
        width="2"
        color="primary"
      />
      Loading your library…
    </p>
    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="dashboard-failed"
    >
      {{ state.message }}
    </v-alert>
    <template v-else>
      <div class="dash__totals">
        <router-link
          class="dash__total"
          :to="{ name: 'library' }"
          data-test="total-books"
        >
          <span class="dash__total-label">Books in collection</span>
          <span class="dash__total-value">{{ state.dashboard.totalBooks }}</span>
        </router-link>
        <router-link
          class="dash__total"
          :to="{ name: 'authors' }"
          data-test="total-authors"
        >
          <span class="dash__total-label">Unique authors</span>
          <span class="dash__total-value">{{ state.dashboard.totalAuthors }}</span>
        </router-link>
      </div>

      <div class="dash__lists">
        <v-card aria-labelledby="top-authors-heading">
          <v-card-title>
            <h2
              id="top-authors-heading"
              class="dash__heading"
            >
              Top 10 authors
            </h2>
          </v-card-title>
          <v-card-text>
            <p
              v-if="state.dashboard.topAuthors.length === 0"
              data-test="authors-empty"
            >
              No books yet. Add one to see your top authors.
            </p>
            <ul
              v-else
              class="dash__rows"
            >
              <li
                v-for="author in state.dashboard.topAuthors"
                :key="Number(author.canonicalAuthorId)"
              >
                <router-link
                  class="dash__row"
                  :to="{ name: 'author-detail', params: { id: String(author.canonicalAuthorId) } }"
                  data-test="top-author"
                >
                  <span class="dash__row-head">
                    <span class="dash__row-name">{{ author.author }}</span>
                    <span class="dash__row-count">{{ author.count }}</span>
                  </span>
                  <v-progress-linear
                    :model-value="barPercent(Number(author.count), authorMax)"
                    color="primary"
                    height="6"
                    rounded
                    aria-hidden="true"
                  />
                </router-link>
              </li>
            </ul>
          </v-card-text>
        </v-card>

        <v-card aria-labelledby="top-genres-heading">
          <v-card-title>
            <h2
              id="top-genres-heading"
              class="dash__heading"
            >
              Top 10 genres
            </h2>
          </v-card-title>
          <v-card-text>
            <p
              v-if="state.dashboard.topGenres.length === 0"
              data-test="genres-empty"
            >
              No genres recorded yet.
            </p>
            <ul
              v-else
              class="dash__rows"
            >
              <li
                v-for="genre in state.dashboard.topGenres"
                :key="genre.genre"
                class="dash__row"
                data-test="top-genre"
              >
                <span class="dash__row-head">
                  <span class="dash__row-name">{{ genre.genre }}</span>
                  <span class="dash__row-count">{{ genre.count }}</span>
                </span>
                <v-progress-linear
                  :model-value="barPercent(Number(genre.count), genreMax)"
                  color="success"
                  height="6"
                  rounded
                  aria-hidden="true"
                />
              </li>
            </ul>
          </v-card-text>
        </v-card>
      </div>
    </template>
  </section>
</template>

<style scoped>
.dash {
  margin-bottom: var(--bc-space-20);
}

.dash__totals,
.dash__lists {
  display: grid;
  gap: var(--bc-space-12);
  margin-bottom: var(--bc-space-12);
}

.dash__total {
  display: flex;
  flex-direction: column;
  padding: var(--bc-space-16);
  border: 1px solid var(--bc-color-faded-ink);
  border-radius: var(--bc-radius);
  color: inherit;
  text-decoration: none;
}

.dash__total-label {
  font-size: 0.875rem;
  letter-spacing: 0.08em;
  text-transform: uppercase;
}

.dash__total-value {
  font-size: 2.5rem;
  line-height: 1.2;
}

.dash__heading {
  font-size: 1.25rem;
  font-weight: 500;
}

.dash__rows {
  display: grid;
  gap: var(--bc-space-12);
  list-style: none;
  margin: 0;
  padding: 0;
}

.dash__row {
  display: block;
  color: inherit;
  text-decoration: none;
}

.dash__row-head {
  display: flex;
  justify-content: space-between;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-4);
}

.dash__row-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

@media (min-width: 600px) {
  .dash__totals {
    grid-template-columns: 1fr 1fr;
  }
}

@media (min-width: 960px) {
  .dash__lists {
    grid-template-columns: 1fr 1fr;
  }
}
</style>
