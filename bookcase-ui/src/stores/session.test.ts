import { beforeEach, describe, expect, it, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { useSessionStore } from './session';
import { SignedOutError } from '../api/http';
import type { CurrentUser } from '../api/currentUser';

describe('session store', () => {
  beforeEach(() => {
    setActivePinia(createPinia());
  });

  it('holds the signed-in user once loaded', async () => {
    const session = useSessionStore();

    await session.load(() => Promise.resolve<CurrentUser>({ kind: 'signed-in', name: 'Drew' }));

    expect(session.state).toEqual({ status: 'ready', user: { kind: 'signed-in', name: 'Drew' } });
  });

  it('holds the error message when reading the user fails', async () => {
    const session = useSessionStore();

    await session.load(() => Promise.reject(new Error('/.auth/me answered 500.')));

    expect(session.state).toEqual({ status: 'failed', message: '/.auth/me answered 500.' });
  });

  it('stays loading when the window is leaving for sign-in', async () => {
    const session = useSessionStore();
    const fetchUser = vi.fn<() => Promise<CurrentUser>>().mockRejectedValue(new SignedOutError());

    await session.load(fetchUser);

    expect(session.state).toEqual({ status: 'loading' });
  });
});
