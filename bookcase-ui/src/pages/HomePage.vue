<script setup lang="ts">
import { useSessionStore } from '../stores/session';

const session = useSessionStore();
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

    <v-btn
      class="home__add"
      :to="{ name: 'add' }"
      color="primary"
      size="large"
      block
      data-test="add-book"
    >
      Add a book
    </v-btn>

    <v-btn
      class="home__back"
      href="/"
      color="primary"
      variant="outlined"
      size="large"
      block
      data-test="back-to-bookcase"
    >
      Back to Bookcase
    </v-btn>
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

.home__add {
  margin-bottom: var(--bc-space-16);
}
</style>
