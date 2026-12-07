<script setup lang="ts">
import { nextTick, onMounted, ref, watch } from 'vue';
import { useRoute } from 'vue-router';
import { getApiClient, type ApiClient } from '../api/client';
import { problemText } from '../api/problemText';
import type { components } from '../api/schema';

type DocumentResponse = components['schemas']['DocumentResponse'];

// `client` lets tests stand in for the server. `document` is the server's
// document name (user-guide or style-guide). The document carries its own top
// heading, so the page adds none.
const props = defineProps<{ client?: ApiClient; document: string }>();

const route = useRoute();
const doc = ref<DocumentResponse | null>(null);
const notFound = ref(false);
const error = ref('');

// /manual and /style share this component, so Vue Router reuses the instance
// when going straight from one to the other. Each load bumps `latest`, and an
// answer for an earlier document is dropped.
let latest = 0;

async function load() {
  const request = ++latest;
  doc.value = null;
  notFound.value = false;
  error.value = '';
  try {
    const client = props.client ?? getApiClient();
    const { data, error: problem, response } = await client.GET('/api/documents/{name}', {
      params: { path: { name: props.document } },
    });
    if (request !== latest) return;
    if (data) {
      doc.value = data;
      // The router's scroll ran before the document arrived, so a link that
      // opened this page at an anchor scrolls to it now.
      await nextTick();
      if (route.hash) window.document.getElementById(decodeURIComponent(route.hash.slice(1)))?.scrollIntoView();
    } else if (response.status === 404) notFound.value = true;
    else error.value = problemText(problem) || `Could not load the document. The server answered ${response.status}.`;
  } catch {
    if (request === latest) error.value = 'Could not load the document. Check your connection and try again.';
  }
}

onMounted(load);
watch(() => props.document, load);
</script>

<template>
  <v-container max-width="960">
    <v-alert
      v-if="notFound"
      id="document-not-found"
      type="warning"
      class="mb-3"
      data-test="document-not-found"
    >
      That document does not exist.
    </v-alert>
    <v-alert
      v-else-if="error"
      type="error"
      class="mb-3"
      data-test="error"
    >
      {{ error }}
    </v-alert>
    <div
      v-else-if="!doc"
      class="d-flex justify-center pa-8"
      data-test="loading"
    >
      <v-progress-circular
        indeterminate
        color="primary"
      />
    </div>
    <template v-else>
      <v-card
        v-if="doc.headings.length > 0"
        id="document-toc"
        variant="outlined"
        class="pa-3 mb-3"
      >
        <div class="text-subtitle-1">
          Contents
        </div>
        <ul>
          <li
            v-for="heading in doc.headings"
            :key="heading.id"
          >
            <router-link
              :to="{ hash: `#${heading.id}` }"
              data-test="toc-link"
            >
              {{ heading.text }}
            </router-link>
          </li>
        </ul>
      </v-card>

      <!-- Safe to render as HTML: the server renders the markdown with raw HTML
           disabled (it is escaped) and rewrites any link whose scheme is not
           http, https or mailto. -->
      <!-- eslint-disable vue/no-v-html -->
      <article
        class="markdown-document"
        v-html="doc.html"
      />
      <!-- eslint-enable vue/no-v-html -->
    </template>
  </v-container>
</template>
