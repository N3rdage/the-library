<script setup lang="ts">
import { useSessionStore } from '../stores/session';

const session = useSessionStore();
</script>

<template>
  <v-container class="home">
    <h1 class="home__title">
      Bookcase
    </h1>

    <v-card
      class="home__card"
      variant="outlined"
    >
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
          variant="tonal"
          data-test="session-failed"
        >
          {{ session.state.message }}
        </v-alert>
      </v-card-text>
    </v-card>

    <v-btn
      class="home__add"
      :to="{ name: 'add' }"
      color="secondary"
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
  max-width: 600px;
  padding: var(--bc-space-20);
}

.home__title {
  color: var(--bc-color-leather);
  font-size: 1.75rem;
  font-weight: 700;
  margin-bottom: var(--bc-space-16);
}

.home__card {
  border-color: var(--bc-color-brass);
  background: var(--bc-color-aged-parchment);
  margin-bottom: var(--bc-space-16);
}

.home__add {
  font-weight: 700;
  margin-bottom: var(--bc-space-16);
}

.home__back {
  font-weight: 700;
}
</style>
