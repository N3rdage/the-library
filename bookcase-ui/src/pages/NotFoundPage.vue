<template>
  <v-container class="not-found">
    <h1 class="bc-page-title">
      Looks like that page wandered off the shelf
    </h1>
    <p
      class="not-found__text"
      data-test="not-found-text"
    >
      We couldn't find the page you were looking for. It might have moved, or never existed.
      Some pages are still in the classic Bookcase.
    </p>
    <div class="not-found__actions">
      <v-btn
        to="/"
        color="primary"
        data-test="home"
      >
        Home
      </v-btn>
      <v-btn
        to="/library"
        color="primary"
        variant="outlined"
        data-test="library"
      >
        Library
      </v-btn>
    </div>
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

.not-found__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--bc-space-8);
}
</style>
