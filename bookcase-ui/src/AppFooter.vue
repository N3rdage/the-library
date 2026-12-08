<script setup lang="ts">
import { onMounted, ref } from 'vue';
import { getApiClient, type ApiClient } from './api/client';
import type { components } from './api/schema';
import { useSessionStore } from './stores/session';

type AppInfo = components['schemas']['AppInfoResponse'];

// `client` lets tests stand in for the server.
const props = defineProps<{ client?: ApiClient }>();

const session = useSessionStore();

// Null until the build is known, and when the server has no commit SHA (a
// local build), so no version shows rather than a placeholder.
const info = ref<AppInfo | null>(null);

onMounted(async () => {
  try {
    const { data } = await (props.client ?? getApiClient()).GET('/api/app-info');
    info.value = data ?? null;
  } catch {
    info.value = null;
  }
});
</script>

<template>
  <v-footer
    class="footer"
    tag="footer"
  >
    <span class="footer__item">&copy; 2026 - Bookcase</span>
    <span class="footer__item">- <router-link
      :to="{ name: 'privacy' }"
      data-test="footer-privacy"
    >Privacy</router-link></span>
    <span class="footer__item">- <router-link
      :to="{ name: 'help' }"
      data-test="footer-help"
    >Help</router-link></span>
    <span
      v-if="session.state.status === 'ready' && session.state.user.kind === 'signed-in'"
      class="footer__item"
      data-test="footer-user"
    >- Signed in as {{ session.state.user.name }}</span>
    <span
      v-else-if="session.state.status === 'ready'"
      class="footer__item"
      data-test="footer-local"
    >- Local development</span>
    <span
      v-else-if="session.state.status === 'failed'"
      class="footer__item"
      :title="session.state.message"
      data-test="footer-session-failed"
    >- Sign-in check failed</span>
    <span
      v-if="info?.shortSha && info.commitUrl"
      class="footer__item"
      data-test="footer-version"
    >- Version: <a
      :href="info.commitUrl"
      target="_blank"
      rel="noopener noreferrer"
    >{{ info.shortSha }}</a></span>
  </v-footer>
</template>

<style scoped>
.footer {
  flex: 0 0 auto;
  flex-wrap: wrap;
  gap: var(--bc-space-4) var(--bc-space-8);
  border-top: 1px solid var(--bc-color-faded-ink);
  color: var(--bc-color-faded-ink);
  font-size: 0.875rem;
}

/* One segment never breaks mid-text, so "Version:" and the SHA stay together
   and the footer wraps between segments on a phone. */
.footer__item {
  display: inline-block;
}

.footer a {
  color: inherit;
}
</style>
