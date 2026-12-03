<template>
  <v-container class="not-found">
    <h1 class="bc-page-title">
      Page not found
    </h1>
    <p class="not-found__text">
      This page is not in the new Bookcase yet.
    </p>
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
  max-width: 960px;
  padding: var(--bc-space-20);
}

.not-found__text {
  margin-bottom: var(--bc-space-12);
}
</style>
