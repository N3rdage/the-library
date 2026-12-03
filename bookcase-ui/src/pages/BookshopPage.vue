<script setup lang="ts">
import { computed, onMounted } from 'vue';
import { useCatalogStore } from '../stores/catalog';

const catalog = useCatalogStore();
catalog.watchConnectivity();

const lastSynced = computed(() => {
  const syncedAt = catalog.meta?.syncedAt;
  return syncedAt ? new Date(syncedAt).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' }) : undefined;
});

onMounted(async () => {
  await catalog.loadCached();
  if (catalog.online) await catalog.refresh();
});
</script>

<template>
  <v-container class="bookshop">
    <h1 class="bc-page-title">
      Bookshop
    </h1>

    <v-alert
      v-if="!catalog.online"
      type="info"
      class="bookshop__note"
      data-test="offline-note"
    >
      Offline: showing the catalogue saved on this device
    </v-alert>

    <v-alert
      v-if="catalog.error"
      type="error"
      class="bookshop__note"
      data-test="refresh-error"
    >
      {{ catalog.error }}
    </v-alert>

    <v-card class="bookshop__card">
      <v-card-text>
        <template v-if="catalog.meta">
          <p data-test="book-count">
            <strong>{{ catalog.meta.bookCount }}</strong> books saved on this device
          </p>
          <p data-test="last-synced">
            Last synced {{ lastSynced }}
          </p>
        </template>
        <p
          v-else-if="catalog.loaded"
          data-test="empty"
        >
          {{ catalog.online ? 'No catalogue is saved on this device yet.' : 'No catalogue is saved on this device yet, and you are offline.' }}
        </p>
      </v-card-text>
    </v-card>

    <v-btn
      color="primary"
      size="large"
      block
      :disabled="catalog.refreshing || !catalog.online"
      :loading="catalog.refreshing"
      data-test="refresh"
      @click="catalog.refresh()"
    >
      Refresh
    </v-btn>
  </v-container>
</template>

<style scoped>
.bookshop {
  max-width: 960px;
  padding: var(--bc-space-20);
}

.bookshop__note,
.bookshop__card {
  margin-bottom: var(--bc-space-16);
}
</style>
