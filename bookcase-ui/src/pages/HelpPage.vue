<script setup lang="ts">
import { helpConcepts, helpSurfaces } from './help';
</script>

<template>
  <v-container max-width="960">
    <h1 class="bc-page-title">
      Help
    </h1>
    <p class="mb-4">
      This page tells you where things are and what the main ideas mean.
      For the full details, read the <router-link
        :to="{ name: 'manual' }"
        data-test="intro-manual-link"
      >manual</router-link>.
    </p>

    <h2 class="text-headline-small mb-2">
      Where things are
    </h2>
    <v-table
      id="help-surfaces"
      density="compact"
      class="mb-6"
    >
      <tbody>
        <tr
          v-for="s in helpSurfaces"
          :key="s.route"
        >
          <td>
            <router-link
              :to="{ name: s.route }"
              data-test="surface-link"
            >
              {{ s.name }}
            </router-link>
          </td>
          <td>
            {{ s.summary }}
            <router-link
              :to="{ name: 'manual', hash: `#${s.manualId}` }"
              data-test="more-link"
            >
              More
            </router-link>
          </td>
        </tr>
      </tbody>
    </v-table>

    <h2 class="text-headline-small mb-2">
      Key concepts
    </h2>
    <p class="mb-2">
      The <router-link
        :to="{ name: 'manual', hash: '#key-concepts' }"
        data-test="concepts-manual-link"
      >manual</router-link> explains each of these in full.
    </p>
    <ul
      id="help-concepts"
      class="help__concepts"
    >
      <li
        v-for="c in helpConcepts"
        :key="c.term"
      >
        <strong>{{ c.term }}.</strong> {{ c.meaning }}
      </li>
    </ul>
  </v-container>
</template>

<style scoped>
.help__concepts {
  padding-left: var(--bc-space-20);
}

.help__concepts li {
  margin-bottom: var(--bc-space-4);
}
</style>
