<script setup lang="ts">
import { computed, ref } from 'vue';
import { useRoute } from 'vue-router';
import AppFooter from './AppFooter.vue';
import { legacyHref } from './pages/appLinks';
import { mdiChevronDown, mdiOpenInNew } from './theme/icons';

const links = [
  { label: 'Home', to: { name: 'home' }, primary: true },
  { label: 'Library', to: { name: 'library' }, primary: true },
  { label: 'Add book', to: { name: 'add' }, primary: true },
  { label: 'Bulk add', to: { name: 'bulk-add' } },
  { label: 'AI assistant', to: { name: 'assistant' } },
  { label: 'Bookshop', to: { name: 'bookshop' } },
  { label: 'Series', to: { name: 'series' }, primary: true },
  { label: 'Shelf order', to: { name: 'shelf-order' } },
  { label: 'Authors', to: { name: 'authors' }, primary: true },
  { label: 'Publishers', to: { name: 'publishers' } },
  { label: 'Genres', to: { name: 'genres' } },
  { label: 'On loan', to: { name: 'loans' } },
  { label: 'Wishlist', to: { name: 'wishlist' }, primary: true },
  { label: 'Duplicates', to: { name: 'duplicates' } },
  { label: 'Tidy-up', to: { name: 'tidy' } },
  { label: 'Collections', to: { name: 'collection-recon' } },
  { label: 'Help', to: { name: 'help' } },
];

const primaryLinks = links.filter((link) => link.primary);
const moreLinks = links.filter((link) => !link.primary);

const route = useRoute();
const moreActive = computed(() => moreLinks.some((link) => link.to.name === route.name));

// The one way out: a full-page link to the legacy (Blazor) app.
const classic = { label: 'Bookcase (legacy)', href: legacyHref('/'), ariaLabel: 'Bookcase (legacy), leaves this app' };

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
          v-for="link in primaryLinks"
          :key="link.label"
          :to="link.to"
          exact
          variant="text"
          class="app__link"
          data-test="nav-link"
        >
          {{ link.label }}
        </v-btn>
        <v-menu>
          <template #activator="{ props: menuProps }">
            <v-btn
              v-bind="menuProps"
              :append-icon="mdiChevronDown"
              variant="text"
              class="app__link"
              :class="{ 'app__link--active': moreActive }"
              data-test="nav-more"
            >
              More
            </v-btn>
          </template>
          <v-list>
            <v-list-item
              v-for="link in moreLinks"
              :key="link.label"
              :to="link.to"
              :title="link.label"
              exact
              data-test="nav-more-link"
            />
            <v-divider />
            <v-list-item
              :href="classic.href"
              :title="classic.label"
              :append-icon="mdiOpenInNew"
              :aria-label="classic.ariaLabel"
              data-test="classic-link"
            />
          </v-list>
        </v-menu>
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
          :title="link.label"
          exact
          data-test="drawer-link"
          @click="drawer = false"
        />
        <v-list-item
          :href="classic.href"
          :title="classic.label"
          :append-icon="mdiOpenInNew"
          :aria-label="classic.ariaLabel"
          data-test="drawer-classic-link"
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
    <app-footer />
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
  white-space: nowrap;
}

.app__link.v-btn--active,
.app__link--active {
  color: var(--bc-color-brass);
}

@media (min-width: 992px) {
  .app__links {
    display: flex;
    flex-wrap: nowrap;
  }

  .app__menu {
    display: none;
  }
}

#main-content:focus {
  outline: none;
}
</style>
