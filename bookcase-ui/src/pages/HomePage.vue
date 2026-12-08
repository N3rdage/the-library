<script setup lang="ts">
import type { ApiClient } from '../api/client';
import HomeDashboard from './HomeDashboard.vue';
import HomeHeroArt from './HomeHeroArt.vue';

// `client` lets tests stand in for the server.
defineProps<{ client?: ApiClient }>();
</script>

<template>
  <v-container class="home">
    <section
      class="home__hero"
      aria-labelledby="home-title"
    >
      <div class="home__hero-text">
        <h1
          id="home-title"
          class="bc-page-title home__title"
        >
          Welcome to your library
        </h1>
        <p class="home__lede">
          A cozy corner for every book you own, every story you've loved, and every one still waiting on the shelf.
        </p>
        <div class="home__actions">
          <v-btn
            color="primary"
            variant="flat"
            :to="{ name: 'add' }"
            data-test="action-add"
          >
            Add a book
          </v-btn>
          <v-btn
            color="primary"
            variant="outlined"
            :to="{ name: 'bookshop' }"
            data-test="action-bookshop"
          >
            Bookshop
          </v-btn>
        </div>
      </div>
      <div class="home__hero-art">
        <home-hero-art />
      </div>
    </section>

    <home-dashboard :client="client" />
  </v-container>
</template>

<style scoped>
.home {
  max-width: 960px;
  padding: var(--bc-space-20);
}

.home__hero {
  display: grid;
  gap: var(--bc-space-8);
  margin-bottom: var(--bc-space-16);
  padding: var(--bc-space-16);
  background: var(--bc-color-aged-parchment);
  border-radius: var(--bc-radius);
  border-bottom: 3px solid var(--bc-color-brass);
}

.home__title {
  font-size: 1.75rem;
  margin-bottom: var(--bc-space-6);
}

.home__lede {
  margin-bottom: var(--bc-space-12);
  color: var(--bc-color-faded-ink);
}

.home__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
}

/* A short band on a phone so the numbers below stay above the fold. */
.home__hero-art {
  height: 110px;
  order: -1;
}

@media (min-width: 768px) {
  .home__hero {
    grid-template-columns: 1.2fr 1fr;
    align-items: center;
    gap: var(--bc-space-24);
    padding: var(--bc-space-24);
  }

  .home__title {
    font-size: 2.125rem;
  }

  .home__hero-art {
    height: auto;
    order: 0;
  }
}
</style>
