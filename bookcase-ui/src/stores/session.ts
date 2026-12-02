import { defineStore } from 'pinia';
import { ref } from 'vue';
import { fetchCurrentUser, type CurrentUser } from '../api/currentUser';
import { SignedOutError } from '../api/http';

export type SessionState =
  | { status: 'loading' }
  | { status: 'ready'; user: CurrentUser }
  | { status: 'failed'; message: string };

export const useSessionStore = defineStore('session', () => {
  const state = ref<SessionState>({ status: 'loading' });

  async function load(fetchUser: () => Promise<CurrentUser> = fetchCurrentUser): Promise<void> {
    state.value = { status: 'loading' };
    try {
      state.value = { status: 'ready', user: await fetchUser() };
    } catch (error) {
      // A SignedOutError means the window is already on its way to sign in:
      // stay on "loading" rather than flash an error.
      if (!(error instanceof SignedOutError)) {
        state.value = {
          status: 'failed',
          message: error instanceof Error ? error.message : 'Could not read who is signed in.',
        };
      }
    }
  }

  return { state, load };
});
