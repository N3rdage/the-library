<script setup lang="ts">
import { reactive, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import { problemText } from '../api/problemText';

type ApiGap = components['schemas']['SeriesGap'];
type ApiOpenSeries = components['schemas']['OpenSeries'];

// The API types write int32 as number | string; the page works in numbers.
interface Gap extends Omit<ApiGap, 'seriesId' | 'ownedCount' | 'expectedCount' | 'missingPositions' | 'ownedBooks'> {
  seriesId: number;
  ownedCount: number;
  expectedCount: number;
  missingPositions: number[];
  ownedBooks: { id: number; title: string; seriesOrderLabel: string | null }[];
}
interface OpenSeries extends Omit<ApiOpenSeries, 'seriesId' | 'ownedCount' | 'highestOwnedOrder' | 'ownedOrders'> {
  seriesId: number;
  ownedCount: number;
  highestOwnedOrder: number;
  ownedOrders: number[];
}

function toGap(g: ApiGap): Gap {
  return {
    ...g,
    seriesId: Number(g.seriesId),
    ownedCount: Number(g.ownedCount),
    expectedCount: Number(g.expectedCount),
    missingPositions: g.missingPositions.map(Number),
    ownedBooks: g.ownedBooks.map((b) => ({ ...b, id: Number(b.id) })),
  };
}

function toOpenSeries(o: ApiOpenSeries): OpenSeries {
  return {
    ...o,
    seriesId: Number(o.seriesId),
    ownedCount: Number(o.ownedCount),
    highestOwnedOrder: Number(o.highestOwnedOrder),
    ownedOrders: o.ownedOrders.map(Number),
  };
}

const defaultOpenCount = 10;

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();
const emit = defineEmits<{ added: [message: string]; failed: [message: string] }>();

const loaded = ref(false);
const loading = ref(false);
const adding = ref(false);
const failure = ref('');
const gaps = ref<Gap[]>([]);
const openSeries = ref<OpenSeries[]>([]);
const selected = reactive<Record<number, number[]>>({});
const openCounts = reactive<Record<number, number | string>>({});

async function check() {
  loading.value = true;
  failure.value = '';
  try {
    const { data, response } = await (props.client ?? getApiClient()).GET('/api/wishlist/gaps');
    if (!data) {
      failure.value = `Could not check for gaps. The server answered ${response.status}.`;
      return;
    }
    gaps.value = data.gaps.map(toGap);
    openSeries.value = data.openSeries.map(toOpenSeries);
    loaded.value = true;
  } catch {
    failure.value = 'Could not check for gaps. Check your connection and try again.';
  } finally {
    loading.value = false;
  }
}

function picked(seriesId: number) {
  return selected[seriesId] ?? [];
}

function isSelected(seriesId: number, slot: number) {
  return picked(seriesId).includes(slot);
}

function toggle(seriesId: number, slot: number) {
  const current = picked(seriesId);
  selected[seriesId] = current.includes(slot) ? current.filter((s) => s !== slot) : [...current, slot];
}

function selectAll(seriesId: number, slots: number[]) {
  selected[seriesId] = [...slots];
}

function clear(seriesId: number) {
  delete selected[seriesId];
}

// A whole number from 1 to 100; anything else falls back to the default or the nearest bound.
function openCount(seriesId: number) {
  const n = Math.trunc(Number(openCounts[seriesId] ?? defaultOpenCount));
  if (!Number.isFinite(n)) return defaultOpenCount;
  return Math.min(100, Math.max(1, n));
}

// The next n slots from the highest owned order + 1, skipping orders already owned.
function nextSlots(open: OpenSeries, n: number) {
  const owned = new Set(open.ownedOrders);
  const slots: number[] = [];
  for (let i = open.highestOwnedOrder + 1; slots.length < n; i++) {
    if (!owned.has(i)) slots.push(i);
  }
  return slots;
}

// Posts the slots; returns how many stubs were new, or undefined after reporting a failure.
async function post(seriesId: number, slots: number[]) {
  adding.value = true;
  try {
    const { data, error, response } = await (props.client ?? getApiClient()).POST(
      '/api/wishlist/series/{seriesId}/slots',
      { params: { path: { seriesId } }, body: { slots } },
    );
    if (data) return Number(data.added);
    emit('failed', problemText(error)
      || `Could not add to your wishlist. The server answered ${response.status}.`);
  } catch {
    emit('failed', 'Could not add to your wishlist. Check your connection and try again.');
  } finally {
    adding.value = false;
  }
  return undefined;
}

function stubs(added: number) {
  return `${added} ${added === 1 ? 'stub' : 'stubs'}`;
}

async function addSelected(seriesId: number) {
  const slots = [...picked(seriesId)].sort((a, b) => a - b);
  if (!slots.length) return;
  const added = await post(seriesId, slots);
  if (added === undefined) return;
  clear(seriesId);
  emit('added', added === 0
    ? 'Selected slots were already on your wishlist — nothing new added.'
    : `Added ${stubs(added)} to your wishlist.`);
}

async function addNext(open: OpenSeries) {
  const n = openCount(open.seriesId);
  const added = await post(open.seriesId, nextSlots(open, n));
  if (added === undefined) return;
  emit('added', added === 0
    ? `All ${n} slots were already on your wishlist — nothing new added.`
    : `Added ${stubs(added)} from ${open.seriesName} to your wishlist.`);
}
</script>

<template>
  <div>
    <v-card
      class="mb-4"
      data-test="gaps-card"
    >
      <v-card-title class="d-flex justify-space-between align-center text-title-large">
        Series gaps
        <v-btn
          v-if="!loaded"
          variant="outlined"
          size="small"
          :loading="loading"
          data-test="check-gaps"
          @click="check"
        >
          Check gaps
        </v-btn>
      </v-card-title>
      <v-card-text>
        <v-alert
          v-if="failure"
          type="error"
          density="compact"
          class="mb-2"
          data-test="gaps-failure"
        >
          {{ failure }}
        </v-alert>
        <p
          v-if="!loaded"
          class="text-body-medium"
          data-test="gaps-hint"
        >
          Tap "Check gaps" to see which numbered series you're missing books from.
        </p>
        <p
          v-else-if="!gaps.length"
          class="text-body-medium"
          data-test="gaps-empty"
        >
          No gaps found — all your numbered series are complete!
        </p>
        <template v-else>
          <div
            v-for="gap in gaps"
            :key="gap.seriesId"
            class="mb-4"
            data-test="gap"
          >
            <div class="d-flex justify-space-between align-start">
              <div>
                <router-link
                  :to="`/series/${gap.seriesId}`"
                  class="font-weight-medium"
                  data-test="gap-series"
                >{{ gap.seriesName }}</router-link>
                <span
                  v-if="gap.author"
                  class="text-body-medium ml-1"
                  data-test="gap-author"
                >by {{ gap.author }}</span>
              </div>
              <v-chip
                size="small"
                color="warning"
                data-test="gap-count"
              >
                {{ gap.ownedCount }} / {{ gap.expectedCount }}
              </v-chip>
            </div>
            <div
              v-if="gap.missingPositions.length"
              class="d-flex flex-wrap ga-1 align-center mt-1"
            >
              <span class="text-body-medium mr-1">Missing — tap to select:</span>
              <v-chip
                v-for="slot in gap.missingPositions"
                :key="slot"
                size="small"
                :color="isSelected(gap.seriesId, slot) ? 'primary' : undefined"
                :variant="isSelected(gap.seriesId, slot) ? 'flat' : 'outlined'"
                data-test="slot"
                @click="toggle(gap.seriesId, slot)"
              >
                #{{ slot }}
              </v-chip>
              <template v-if="picked(gap.seriesId).length">
                <v-btn
                  size="small"
                  color="success"
                  class="ml-2"
                  :disabled="adding"
                  data-test="add-selected"
                  @click="addSelected(gap.seriesId)"
                >
                  Add {{ picked(gap.seriesId).length }} to wishlist
                </v-btn>
                <v-btn
                  size="small"
                  variant="text"
                  data-test="clear-selected"
                  @click="clear(gap.seriesId)"
                >
                  Clear
                </v-btn>
              </template>
              <v-btn
                v-else
                size="small"
                variant="text"
                data-test="select-all"
                @click="selectAll(gap.seriesId, gap.missingPositions)"
              >
                Select all
              </v-btn>
            </div>
            <details class="mt-1">
              <summary
                class="text-body-medium"
                data-test="owned-summary"
              >
                You have {{ gap.ownedBooks.length }} books
              </summary>
              <ul class="text-body-medium ml-4">
                <li
                  v-for="book in gap.ownedBooks"
                  :key="book.id"
                  data-test="owned-book"
                >
                  <span v-if="book.seriesOrderLabel">#{{ book.seriesOrderLabel }} </span>
                  <router-link :to="{ name: 'book-detail', params: { id: String(book.id) } }">
                    {{ book.title }}
                  </router-link>
                </li>
              </ul>
            </details>
          </div>
        </template>
      </v-card-text>
    </v-card>

    <v-card
      v-if="loaded && openSeries.length"
      class="mb-4"
      data-test="open-card"
    >
      <v-card-title class="text-title-large">
        Open-ended series
      </v-card-title>
      <v-card-text>
        <p class="text-body-medium mb-3">
          Numbered series with no expected total. Pick how many forward slots to add to your wishlist as stubs — search-and-add later to fill in real titles + covers.
        </p>
        <div
          v-for="open in openSeries"
          :key="open.seriesId"
          class="mb-3"
          data-test="open-series"
        >
          <div>
            <router-link
              :to="`/series/${open.seriesId}`"
              class="font-weight-medium"
              data-test="open-series-link"
            >{{ open.seriesName }}</router-link>
            <span
              v-if="open.author"
              class="text-body-medium ml-1"
            >by {{ open.author }}</span>
            <span
              class="text-body-medium ml-1"
              data-test="open-owned"
            >— you own {{ open.ownedCount }}</span>
            <span
              v-if="open.highestOwnedOrder > 0"
              class="text-body-medium ml-1"
              data-test="open-highest"
            >(highest #{{ open.highestOwnedOrder }})</span>
          </div>
          <div class="d-flex flex-wrap ga-2 align-center text-body-medium">
            <span>Add the next</span>
            <v-text-field
              :model-value="openCounts[open.seriesId] ?? defaultOpenCount"
              type="number"
              min="1"
              max="100"
              density="compact"
              hide-details
              class="open-count"
              data-test="open-count"
              @update:model-value="openCounts[open.seriesId] = $event"
            />
            <span>missing slots, starting from #{{ open.highestOwnedOrder + 1 }}</span>
            <v-btn
              size="small"
              color="success"
              :disabled="adding"
              data-test="open-add"
              @click="addNext(open)"
            >
              Add to wishlist
            </v-btn>
          </div>
        </div>
      </v-card-text>
    </v-card>
  </div>
</template>

<style scoped>
.open-count {
  max-width: 100px;
}
</style>
