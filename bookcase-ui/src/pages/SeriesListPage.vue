<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { useDisplay } from 'vuetify';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { completion } from './seriesList';

type SeriesListItem = components['schemas']['SeriesListItem'];
type SeriesType = components['schemas']['SeriesType'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();
const { mdAndUp } = useDisplay();

type LoadState =
  | { status: 'loading' }
  | { status: 'ready' }
  | { status: 'failed'; message: string };

const typeItems = [
  { title: 'All', value: '' },
  { title: 'Series', value: 'Series' },
  { title: 'Collection', value: 'Collection' },
];

const state = ref<LoadState>({ status: 'loading' });
const items = ref<SeriesListItem[]>([]);
const search = ref('');
const type = ref<SeriesType | ''>('');

async function load() {
  state.value = { status: 'loading' };
  try {
    const { data, response } = await (props.client ?? getApiClient()).GET('/api/series', {
      params: { query: { search: search.value.trim() || undefined, type: type.value || undefined } },
    });
    if (!data) {
      state.value = { status: 'failed', message: `The server answered ${response.status}.` };
      return;
    }
    items.value = data;
    state.value = { status: 'ready' };
  } catch {
    state.value = { status: 'failed', message: 'Could not reach the server. Check your connection and try again.' };
  }
}

function clear() {
  search.value = '';
  type.value = '';
  return load();
}

onMounted(load);
</script>

<template>
  <v-container class="series-list">
    <div class="series-list__header">
      <h1 class="bc-page-title">
        Series &amp; Collections
      </h1>
      <div class="d-flex ga-2">
        <v-btn
          to="/series/add-set"
          variant="outlined"
          data-test="add-set"
        >
          Add a set
        </v-btn>
        <v-btn
          to="/series/new"
          color="primary"
          data-test="new-series"
        >
          New series
        </v-btn>
      </div>
    </div>

    <v-row
      density="compact"
      class="series-list__filters"
    >
      <v-col
        cols="12"
        md="5"
      >
        <v-text-field
          v-model="search"
          label="Search"
          placeholder="Name or author..."
          hide-details
          data-test="search"
          @keydown.enter="load"
        />
      </v-col>
      <v-col
        cols="8"
        md="3"
      >
        <v-select
          v-model="type"
          :items="typeItems"
          label="Type"
          hide-details
          data-test="type"
          @update:model-value="load"
        />
      </v-col>
      <v-col
        cols="4"
        md="1"
      >
        <v-btn
          variant="outlined"
          block
          title="Clear filters"
          aria-label="Clear filters"
          data-test="clear"
          @click="clear"
        >
          &times;
        </v-btn>
      </v-col>
    </v-row>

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

    <v-alert
      v-else-if="state.status === 'failed'"
      type="error"
      data-test="failed"
    >
      {{ state.message }}
    </v-alert>

    <div
      v-else-if="!items.length"
      class="series-list__empty"
      data-test="empty"
    >
      <p>No series or collections found.</p>
      <v-btn
        to="/series/new"
        color="primary"
        size="small"
      >
        Create your first series
      </v-btn>
    </div>

    <table
      v-else-if="mdAndUp"
      class="series-list__table"
      data-test="table"
    >
      <thead>
        <tr>
          <th>Name</th>
          <th>Author</th>
          <th>Type</th>
          <th>Books</th>
        </tr>
      </thead>
      <tbody>
        <tr
          v-for="item in items"
          :key="item.id"
          data-test="row"
        >
          <td>
            <router-link
              :to="`/series/${item.id}`"
              class="series-list__name"
              data-test="name"
            >
              {{ item.name }}
            </router-link>
          </td>
          <td data-test="author">
            {{ item.author ?? '—' }}
          </td>
          <td>
            <v-chip
              size="small"
              variant="outlined"
              data-test="type-chip"
            >
              {{ item.type }}
            </v-chip>
          </td>
          <td>
            <v-chip
              size="small"
              :color="completion(item).color"
              :variant="completion(item).color ? 'flat' : 'outlined'"
              data-test="completion"
            >
              {{ completion(item).text }}
            </v-chip>
          </td>
        </tr>
      </tbody>
    </table>

    <template v-else>
      <div
        v-for="item in items"
        :key="item.id"
        class="series-list__card"
        data-test="row"
      >
        <div class="series-list__card-body">
          <router-link
            :to="`/series/${item.id}`"
            class="series-list__name"
            data-test="name"
          >
            {{ item.name }}
          </router-link>
          <div
            class="series-list__secondary"
            data-test="author"
          >
            {{ item.author ?? 'Various / unspecified' }}
          </div>
        </div>
        <div class="series-list__chips">
          <v-chip
            size="small"
            variant="outlined"
            data-test="type-chip"
          >
            {{ item.type }}
          </v-chip>
          <v-chip
            size="small"
            :color="completion(item).color"
            :variant="completion(item).color ? 'flat' : 'outlined'"
            data-test="completion"
          >
            {{ completion(item).text }}
          </v-chip>
        </div>
      </div>
    </template>
  </v-container>
</template>

<style scoped>
.series-list {
  max-width: var(--bc-page-width);
  padding: var(--bc-space-20);
}

.series-list__header {
  align-items: center;
  display: flex;
  justify-content: space-between;
}

.series-list__filters {
  margin-bottom: var(--bc-space-16);
}

.series-list__empty {
  align-items: center;
  color: var(--bc-color-faded-ink);
  display: flex;
  flex-direction: column;
  gap: var(--bc-space-8);
  padding: var(--bc-space-24);
}

.series-list__table {
  border-collapse: collapse;
  width: 100%;
}

.series-list__table th {
  color: var(--bc-color-faded-ink);
  font-weight: 500;
  padding: var(--bc-space-8);
  text-align: left;
}

.series-list__table td {
  border-top: 1px solid var(--bc-color-aged-parchment);
  padding: var(--bc-space-8);
}

.series-list__name {
  color: var(--bc-color-ink);
  font-weight: 500;
}

.series-list__secondary {
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
}

.series-list__card {
  align-items: center;
  border-bottom: 1px solid var(--bc-color-aged-parchment);
  display: flex;
  gap: var(--bc-space-12);
  justify-content: space-between;
  padding: var(--bc-space-12) 0;
}

.series-list__card-body {
  min-width: 0;
}

.series-list__chips {
  display: flex;
  flex-shrink: 0;
  gap: var(--bc-space-4);
}
</style>
