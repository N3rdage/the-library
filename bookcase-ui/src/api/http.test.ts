import { describe, expect, it, vi } from 'vitest';
import {
  apiFetch,
  fallbackReturnPath,
  loginUrl,
  refreshPath,
  sameOriginUrl,
  SignedOutError,
  type BrowserLocation,
  type HttpEnvironment,
} from './http';

const origin = 'https://books.example';

function answer(status: number, redirected = false): Response {
  const response = new Response(status === 204 ? null : 'body', { status });
  Object.defineProperty(response, 'redirected', { value: redirected });
  return response;
}

function environment(answers: Response[], path = '/app/books/7', search = '?tab=copies', hash = '#loans') {
  const fetch = vi.fn<HttpEnvironment['fetch']>();
  for (const a of answers) {
    fetch.mockResolvedValueOnce(a);
  }
  const assign = vi.fn<(url: string) => void>();
  const location: BrowserLocation = { origin, pathname: path, search, hash, assign };
  return { fetch, assign, env: { fetch, location } satisfies HttpEnvironment };
}

function headerOf(init: RequestInit | undefined, name: string): string | null {
  return new Headers(init?.headers).get(name);
}

const expectedLogin =
  '/.auth/login/aad?post_login_redirect_uri=' + encodeURIComponent('/app/books/7?tab=copies#loans');

describe('apiFetch', () => {
  it('sends X-Requested-With and same-origin credentials, and keeps the caller’s headers', async () => {
    const { fetch, env } = environment([answer(200)]);

    const response = await apiFetch('/api/books', { headers: { Accept: 'application/json' } }, env);

    expect(response.status).toBe(200);
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(fetch.mock.calls[0]?.[0]).toBe(`${origin}/api/books`);
    const init = fetch.mock.calls[0]?.[1];
    expect(headerOf(init, 'X-Requested-With')).toBe('XMLHttpRequest');
    expect(headerOf(init, 'Accept')).toBe('application/json');
    expect(init?.credentials).toBe('same-origin');
  });

  it('passes a non-auth error answer straight back without refreshing', async () => {
    const { fetch, assign, env } = environment([answer(500)]);

    const response = await apiFetch('/api/books', {}, env);

    expect(response.status).toBe(500);
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(assign).not.toHaveBeenCalled();
  });

  it('on a 401 refreshes once with the header, then retries the request once', async () => {
    const { fetch, assign, env } = environment([answer(401), answer(204), answer(200)]);

    const response = await apiFetch('/api/books', { method: 'POST', body: '{}' }, env);

    expect(response.status).toBe(200);
    expect(fetch).toHaveBeenCalledTimes(3);
    const [refreshUrl, refreshInit] = fetch.mock.calls[1] ?? [];
    expect(refreshUrl).toBe(refreshPath);
    expect(refreshInit?.method).toBe('GET');
    expect(headerOf(refreshInit, 'X-Requested-With')).toBe('XMLHttpRequest');
    expect(refreshInit?.credentials).toBe('same-origin');
    const [retryUrl, retryInit] = fetch.mock.calls[2] ?? [];
    expect(retryUrl).toBe(`${origin}/api/books`);
    expect(retryInit?.method).toBe('POST');
    expect(retryInit?.body).toBe('{}');
    expect(headerOf(retryInit, 'X-Requested-With')).toBe('XMLHttpRequest');
    expect(assign).not.toHaveBeenCalled();
  });

  it('treats a redirected answer as signed out', async () => {
    const { fetch, env } = environment([answer(200, true), answer(204), answer(200)]);

    const response = await apiFetch('/api/books', {}, env);

    expect(response.status).toBe(200);
    expect(fetch.mock.calls[1]?.[0]).toBe(refreshPath);
  });

  it('sends the window to sign in, with the current path, when the refresh is refused', async () => {
    const { fetch, assign, env } = environment([answer(401), answer(401)]);

    await expect(apiFetch('/api/books', {}, env)).rejects.toBeInstanceOf(SignedOutError);

    expect(fetch).toHaveBeenCalledTimes(2);
    expect(assign).toHaveBeenCalledExactlyOnceWith(expectedLogin);
  });

  it('sends the window to sign in when the refresh answer was redirected', async () => {
    const { fetch, assign, env } = environment([answer(401), answer(200, true)]);

    await expect(apiFetch('/api/books', {}, env)).rejects.toBeInstanceOf(SignedOutError);

    expect(fetch).toHaveBeenCalledTimes(2);
    expect(assign).toHaveBeenCalledExactlyOnceWith(expectedLogin);
  });

  it('does not refresh a second time when the retry is signed out too', async () => {
    const { fetch, assign, env } = environment([answer(401), answer(204), answer(401)]);

    await expect(apiFetch('/api/books', {}, env)).rejects.toBeInstanceOf(SignedOutError);

    expect(fetch).toHaveBeenCalledTimes(3);
    expect(fetch.mock.calls.filter(([url]) => url === refreshPath)).toHaveLength(1);
    expect(assign).toHaveBeenCalledExactlyOnceWith(expectedLogin);
  });

  it('lets a network failure of the refresh propagate rather than leave for sign-in', async () => {
    const { fetch, assign, env } = environment([answer(401)]);
    fetch.mockRejectedValueOnce(new TypeError('Failed to fetch'));

    await expect(apiFetch('/api/books', {}, env)).rejects.toBeInstanceOf(TypeError);

    expect(assign).not.toHaveBeenCalled();
  });

  it('refuses a stream body, which the retry could not send again', async () => {
    const { fetch, env } = environment([answer(200)]);

    await expect(
      apiFetch('/api/books', { method: 'POST', body: new ReadableStream() }, env),
    ).rejects.toThrow('cannot send a stream body');

    expect(fetch).not.toHaveBeenCalled();
  });

  it.each([
    'https://evil.example/api',
    '//evil.example/api',
    '/\\evil.example/api',
    'api/books',
    '/\t/evil.example/api',
    '/\n/evil.example/api',
    '/\t\\evil.example/api',
  ])(
    'refuses to call %s, which is not a path on this origin',
    async (path) => {
      const { fetch, env } = environment([answer(200)]);

      await expect(apiFetch(path, {}, env)).rejects.toThrow('only calls paths on this origin');

      expect(fetch).not.toHaveBeenCalled();
    },
  );
});

describe('loginUrl', () => {
  it('returns to the current path, query and hash, encoded', () => {
    expect(loginUrl({ origin, pathname: '/app/', search: '?q=a&b=c', hash: '' })).toBe(
      '/.auth/login/aad?post_login_redirect_uri=%2Fapp%2F%3Fq%3Da%26b%3Dc',
    );
  });

  it.each([
    '//evil.example/',
    '/\\evil.example/',
    '/\t/evil.example/',
    '/.//evil.example/',
    '/./\\evil.example/',
    '/a/..//evil.example/',
    '/%2e//evil.example/',
  ])('returns to the app base instead of %j, which leaves the origin', (pathname) => {
    expect(loginUrl({ origin, pathname, search: '', hash: '' })).toBe(
      `/.auth/login/aad?post_login_redirect_uri=${encodeURIComponent(import.meta.env.BASE_URL)}`,
    );
  });

  it('takes the fallback return path from the build base', () => {
    expect(fallbackReturnPath).toBe(import.meta.env.BASE_URL);
  });
});

describe('sameOriginUrl', () => {
  it.each([
    ['/app/', true],
    ['/.auth/me', true],
    ['/api/books?q=a', true],
    ['//evil.example/', false],
    ['/\\evil.example', false],
    ['/\t\\evil.example', false],
    ['/\t/evil.example/x', false],
    ['/\n/evil.example/x', false],
    ['/\r\n/evil.example', false],
    ['https://evil.example/', false],
    ['', false],
    ['app/', false],
  ])('%j -> %s', (path, expected) => {
    expect(sameOriginUrl(path, origin) !== null).toBe(expected);
  });
});
