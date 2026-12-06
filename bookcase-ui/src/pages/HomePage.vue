<script setup lang="ts">
import type { ApiClient } from '../api/client';
import { useSessionStore } from '../stores/session';
import { mdiOpenInNew } from '../theme/icons';
import { classicLinks } from './classicLinks';
import HomeDashboard from './HomeDashboard.vue';

// `client` lets tests stand in for the server.
defineProps<{ client?: ApiClient }>();

const session = useSessionStore();

const appPages = [
  { name: 'library', label: 'Library', description: 'Search, filter and group the books you own.' },
  { name: 'add', label: 'Add a book', description: 'Scan or type an ISBN, or photograph a cover, and save it to the library.' },
  { name: 'bulk-add', label: 'Bulk add', description: 'Scan or type a pile of ISBNs and save the found books in one go.' },
  { name: 'bookshop', label: 'Bookshop', description: 'Check what you own while you are in a shop.' },
  { name: 'series', label: 'Series', description: 'Series and collections, with the books in each and their order.' },
  { name: 'authors', label: 'Authors', description: 'Every author and pen name, with their works, books and series; delete unused ones.' },
  { name: 'loans', label: 'On loan', description: 'Who has borrowed which book, and lend a book to someone.' },
  { name: 'wishlist', label: 'Wishlist', description: 'Keep a list of books to buy, and fill the gaps in a series.' },
];
</script>

<template>
  <v-container class="home">
    <h1 class="bc-page-title">
      Bookcase
    </h1>

    <v-card class="home__card">
      <v-card-text>
        <p
          v-if="session.state.status === 'loading'"
          data-test="session-loading"
        >
          <v-progress-circular
            indeterminate
            size="18"
            width="2"
            color="primary"
          />
          Checking who is signed in…
        </p>
        <p
          v-else-if="session.state.status === 'ready' && session.state.user.kind === 'signed-in'"
          data-test="session-user"
        >
          Signed in as <strong>{{ session.state.user.name }}</strong>
        </p>
        <p
          v-else-if="session.state.status === 'ready' && session.state.user.kind === 'local-development'"
          data-test="session-local"
        >
          Local development: no sign-in in front of this app.
        </p>
        <v-alert
          v-else-if="session.state.status === 'failed'"
          type="error"
          data-test="session-failed"
        >
          {{ session.state.message }}
        </v-alert>
      </v-card-text>
    </v-card>

    <home-dashboard :client="client" />

    <ul
      class="home__pages"
      aria-label="Pages in this app"
    >
      <li
        v-for="page in appPages"
        :key="page.name"
      >
        <router-link
          class="home__page"
          :to="{ name: page.name }"
          :data-test="`page-${page.name}`"
        >
          <span class="home__page-title">{{ page.label }}</span>
          <span class="home__page-text">{{ page.description }}</span>
        </router-link>
      </li>
    </ul>

    <section
      class="home__classic"
      aria-labelledby="classic-heading"
    >
      <h2
        id="classic-heading"
        class="home__classic-title"
      >
        Still in the classic Bookcase
      </h2>
      <p>
        These pages have not moved yet. Each one opens the classic Bookcase.
      </p>
      <ul class="home__classic-list">
        <li
          v-for="link in classicLinks"
          :key="link.href"
        >
          <a
            :href="link.href"
            :aria-label="`${link.label} (classic, leaves this app)`"
            data-test="classic-link"
          >
            {{ link.label }}
            <v-icon
              :icon="mdiOpenInNew"
              size="small"
            />
          </a>
        </li>
      </ul>
    </section>
  </v-container>
</template>

<style scoped>
.home {
  max-width: 960px;
  padding: var(--bc-space-20);
}

.home__card {
  margin-bottom: var(--bc-space-16);
}

.home__pages,
.home__classic-list {
  list-style: none;
  margin: 0;
  padding: 0;
}

.home__pages {
  display: grid;
  gap: var(--bc-space-12);
  margin-bottom: var(--bc-space-20);
}

.home__page {
  display: block;
  padding: var(--bc-space-16);
  border: 1px solid var(--bc-color-faded-ink);
  border-radius: var(--bc-radius);
  color: inherit;
  text-decoration: none;
}

.home__page-title {
  display: block;
  font-weight: 500;
}

.home__page-text {
  display: block;
}

.home__classic-title {
  font-size: 1.25rem;
  margin-bottom: var(--bc-space-8);
}

.home__classic-list {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8) var(--bc-space-16);
  margin-top: var(--bc-space-12);
}
</style>
