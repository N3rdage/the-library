import { describe, expect, it, vi } from 'vitest';
import { createApiClient, getApiClient } from './client';
import { refreshPath, type BrowserLocation, type HttpEnvironment } from './http';

const origin = 'https://books.example';

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}

function environment(answers: Response[]) {
  const fetch = vi.fn<HttpEnvironment['fetch']>();
  for (const a of answers) {
    fetch.mockResolvedValueOnce(a);
  }
  const location: BrowserLocation = { origin, pathname: '/app/', search: '', hash: '', assign: vi.fn() };
  return { fetch, env: { fetch, location } satisfies HttpEnvironment };
}

describe('createApiClient', () => {
  it('sends a typed GET through apiFetch with X-Requested-With', async () => {
    const options = [{ id: 3, name: 'Foundation', type: 'Series' }];
    const { fetch, env } = environment([json(200, options)]);

    const { data } = await createApiClient(env).GET('/api/series/options');

    expect(data).toEqual(options);
    const [url, init] = fetch.mock.calls[0] ?? [];
    expect(url).toBe(`${origin}/api/series/options`);
    expect(init?.method).toBe('GET');
    expect(init?.credentials).toBe('same-origin');
    expect(new Headers(init?.headers).get('X-Requested-With')).toBe('XMLHttpRequest');
  });

  it('sends a JSON POST body as bytes and reads the typed answer', async () => {
    const { fetch, env } = environment([json(200, [])]);
    const body = { candidates: [], hints: null };

    const { data } = await createApiClient(env).POST('/api/lookups/photo/rank', { body });

    expect(data).toEqual([]);
    const [, init] = fetch.mock.calls[0] ?? [];
    expect(init?.method).toBe('POST');
    expect(new Headers(init?.headers).get('Content-Type')).toBe('application/json');
    expect(JSON.parse(new TextDecoder().decode(init?.body as ArrayBuffer))).toEqual(body);
  });

  it('refreshes after a 401 and retries the same body', async () => {
    const { fetch, env } = environment([json(401, {}), new Response(null, { status: 204 }), json(200, [])]);

    const { data } = await createApiClient(env).POST('/api/lookups/photo/rank', {
      body: { candidates: [], hints: null },
    });

    expect(data).toEqual([]);
    expect(fetch).toHaveBeenCalledTimes(3);
    expect(fetch.mock.calls[1]?.[0]).toBe(refreshPath);
    const sent = (i: number) => new TextDecoder().decode(fetch.mock.calls[i]?.[1]?.body as ArrayBuffer);
    expect(sent(2)).toBe(sent(0));
  });

  it('builds the default client on first use and keeps it', () => {
    expect(getApiClient()).toBe(getApiClient());
  });
});
