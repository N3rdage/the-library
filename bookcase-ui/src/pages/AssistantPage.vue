<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from '../api/client';
import type { components } from '../api/schema';
import AssistantAdvisorCard from './AssistantAdvisorCard.vue';
import AssistantCollectionCard from './AssistantCollectionCard.vue';
import AssistantGenreCleanupCard from './AssistantGenreCleanupCard.vue';
import AssistantShoppingCard from './AssistantShoppingCard.vue';
import { formatUsageLine } from './assistantUsage';

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

const providers = ref<components['schemas']['AIProvider'][]>([]);
const provider = ref<components['schemas']['AIProvider'] | null>(null);
const usageLine = ref<string | null>(null);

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

// Without providers the picker is left out and the server picks its default.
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
      <v-select
        v-if="providers.length > 0"
        v-model="provider"
        :items="providers"
        label="AI provider"
        density="compact"
        hide-details
        max-width="260"
        data-test="provider"
      />
    </div>

    <p
      v-if="usageLine"
      class="text-body-2 text-medium-emphasis mb-3"
      data-test="usage"
    >
      {{ usageLine }}
    </p>

    <AssistantAdvisorCard
      :client="api()"
      :provider="provider"
      @used="loadUsage"
    />
    <AssistantGenreCleanupCard
      :client="api()"
      :provider="provider"
      @used="loadUsage"
    />
    <AssistantCollectionCard
      :client="api()"
      :provider="provider"
      @used="loadUsage"
    />
    <AssistantShoppingCard
      :client="api()"
      :provider="provider"
      @used="loadUsage"
    />
  </v-container>
</template>
