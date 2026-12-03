<script setup lang="ts">
import { ref } from 'vue';

const links = [
  { label: 'Home', to: { name: 'home' } },
  { label: 'Add book', to: { name: 'add' } },
  { label: 'Bookshop', to: { name: 'bookshop' } },
  { label: 'Back to Bookcase', href: '/' },
];

const drawer = ref(false);
const main = ref<{ $el: HTMLElement } | null>(null);

function skipToMain() {
  main.value?.$el.focus();
}
</script>

<template>
  <v-app>
    <a
      class="bc-skip-link"
      href="#main-content"
      data-test="skip-link"
      @click.prevent="skipToMain"
    >Skip to main content</a>
    <v-app-bar
      color="appbar"
      density="comfortable"
      flat
    >
      <v-app-bar-title>
        <router-link
          class="app__brand"
          :to="{ name: 'home' }"
        >
          Bookcase
        </router-link>
      </v-app-bar-title>
      <nav
        class="app__links"
        aria-label="Main"
      >
        <v-btn
          v-for="link in links"
          :key="link.label"
          :to="link.to"
          :href="link.href"
          exact
          variant="text"
          class="app__link"
          data-test="nav-link"
        >
          {{ link.label }}
        </v-btn>
      </nav>
      <v-app-bar-nav-icon
        class="app__menu"
        aria-label="Open menu"
        data-test="menu"
        @click="drawer = !drawer"
      />
    </v-app-bar>
    <v-navigation-drawer
      v-model="drawer"
      location="right"
      temporary
    >
      <v-list nav>
        <v-list-item
          v-for="link in links"
          :key="link.label"
          :to="link.to"
          :href="link.href"
          :title="link.label"
          exact
          data-test="drawer-link"
          @click="drawer = false"
        />
      </v-list>
    </v-navigation-drawer>
    <v-main
      id="main-content"
      ref="main"
      tabindex="-1"
    >
      <router-view />
    </v-main>
  </v-app>
</template>

<style scoped>
.app__brand {
  color: var(--bc-color-parchment);
  font-weight: 500;
  text-decoration: none;
}

.app__links {
  display: none;
  margin-right: var(--bc-space-8);
}

.app__link {
  color: rgba(242, 234, 219, 0.85);
  letter-spacing: normal;
  text-transform: none;
}

.app__link.v-btn--active {
  color: var(--bc-color-brass);
}

@media (min-width: 992px) {
  .app__links {
    display: flex;
  }

  .app__menu {
    display: none;
  }
}

#main-content:focus {
  outline: none;
}
</style>
