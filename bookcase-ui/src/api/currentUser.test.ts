import { describe, expect, it, vi } from 'vitest';
import { authMePath, displayNameFrom, fetchCurrentUser } from './currentUser';
import type { apiFetch } from './http';

function fetcherAnswering(status: number, body?: unknown) {
  return vi.fn<typeof apiFetch>().mockResolvedValue(
    new Response(body === undefined ? null : JSON.stringify(body), { status }),
  );
}

describe('fetchCurrentUser', () => {
  it('reads the name claim of the first identity from /.auth/me', async () => {
    const fetcher = fetcherAnswering(200, [
      {
        user_id: 'drew@example.test',
        user_claims: [
          { typ: 'preferred_username', val: 'drew@example.test' },
          { typ: 'name', val: 'Drew' },
        ],
      },
    ]);

    await expect(fetchCurrentUser(fetcher)).resolves.toEqual({ kind: 'signed-in', name: 'Drew' });
    expect(fetcher).toHaveBeenCalledExactlyOnceWith(authMePath);
  });

  it('treats a 404 as local development without Easy Auth', async () => {
    await expect(fetchCurrentUser(fetcherAnswering(404))).resolves.toEqual({ kind: 'local-development' });
  });

  it('fails on any other error status', async () => {
    await expect(fetchCurrentUser(fetcherAnswering(500))).rejects.toThrow('/.auth/me answered 500.');
  });
});

describe('displayNameFrom', () => {
  it('falls back to user_id when there is no name claim', () => {
    expect(displayNameFrom([{ user_id: 'drew@example.test', user_claims: [{ typ: 'email', val: 'x' }] }])).toBe(
      'drew@example.test',
    );
  });

  it('falls back to user_id when the name claim is blank', () => {
    expect(displayNameFrom([{ user_id: 'drew@example.test', user_claims: [{ typ: 'name', val: '  ' }] }])).toBe(
      'drew@example.test',
    );
  });

  it.each([[[]], [{}], [null], [[null]], [[{ user_claims: [] }]]])('rejects %j, which names nobody', (body) => {
    expect(() => displayNameFrom(body)).toThrow();
  });
});
