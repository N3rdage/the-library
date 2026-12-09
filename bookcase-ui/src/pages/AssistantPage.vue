<script setup lang="ts">
import { onMounted, ref, watch } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import AssistantAdvisorCard from './AssistantAdvisorCard.vue';
import AssistantCollectionCard from './AssistantCollectionCard.vue';
import AssistantGenreCleanupCard from './AssistantGenreCleanupCard.vue';
import AssistantShoppingCard from './AssistantShoppingCard.vue';
import { providerItems } from './aiProviders';
import { formatUsageLine } from './assistantUsage';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

const providers = ref<components['schemas']['AIProvider'][]>([]);
const provider = ref<components['schemas']['AIProvider'] | null>(null);
const usageLine = ref<string | null>(null);
const calls = ref(0);

function api(): ApiClient {
  return props.client ?? getApiClient();
}

// Without a usage reading the line is left out.
async function loadUsage() {
  try {
    const { data } = await api().GET('/api/ai/usage');
    if (data) usageLine.value = formatUsageLine(data.lines);
  } catch {
    usageLine.value = null;
  }
}

// Each card announces every AI request as it finishes; only answered ones count,
// and the count restarts with the provider.
function used(answered: boolean) {
  if (answered) calls.value++;
  void loadUsage();
}

watch(provider, () => {
  calls.value = 0;
});

// Without providers the picker gives way to a note.
async function loadProviders() {
  try {
    const { data } = await api().GET('/api/ai/providers');
    if (data) {
      providers.value = data.providers;
      provider.value = data.defaultProvider ?? data.providers[0] ?? null;
    }
  } catch {
    providers.value = [];
  }
}

onMounted(() => Promise.all([loadProviders(), loadUsage()]));
</script>

<template>
  <v-container max-width="960">
    <div class="d-flex flex-wrap align-center justify-space-between ga-2 mb-3">
      <h1 class="bc-page-title">
        AI Assistant
      </h1>
      <div
        v-if="providers.length > 0"
        class="d-flex align-center ga-2"
      >
        <v-select
          v-model="provider"
          :items="providerItems(providers)"
          label="AI provider"
          density="compact"
          hide-details
          min-width="240"
          data-test="provider"
        />
        <v-chip
          size="small"
          variant="outlined"
          data-test="calls"
        >
          {{ calls }} calls
        </v-chip>
      </div>
      <span
        v-else
        class="text-body-medium text-medium-emphasis"
        data-test="no-provider"
      >
        No AI provider configured
      </span>
    </div>

    <p
      v-if="usageLine"
      class="text-body-medium text-medium-emphasis mb-3"
      data-test="usage"
    >
      {{ usageLine }}
    </p>

    <AssistantAdvisorCard
      :client="api()"
      :provider="provider"
      @used="used"
    />
    <AssistantGenreCleanupCard
      :client="api()"
      :provider="provider"
      @used="used"
    />
    <AssistantCollectionCard
      :client="api()"
      :provider="provider"
      @used="used"
    />
    <AssistantShoppingCard
      :client="api()"
      :provider="provider"
      @used="used"
    />
  </v-container>
</template>
