<template>
  <v-container class="not-found">
    <h1 class="not-found__title">
      Page not found
    </h1>
    <p>This page is not in the new Bookcase yet.</p>
    <v-btn
      to="/"
      color="primary"
      variant="outlined"
    >
      Home
    </v-btn>
  </v-container>
</template>

<style scoped>
.not-found {
  max-width: 600px;
  padding: var(--bc-space-20);
}

.not-found__title {
  font-size: 1.5rem;
  margin-bottom: var(--bc-space-12);
}
</style>
