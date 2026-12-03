import createClient from 'openapi-fetch';
import { apiFetch, type HttpEnvironment } from './http';
import type { paths } from './schema';

// openapi-fetch hands its fetch a Request. apiFetch takes a same-origin path
// and a RequestInit, and may send the request twice, so the body is read into
// memory once rather than passed on as a stream.
async function sendThroughApiFetch(request: Request, environment?: HttpEnvironment): Promise<Response> {
  const url = new URL(request.url);
  const hasBody = request.method !== 'GET' && request.method !== 'HEAD';
  return apiFetch(
    `${url.pathname}${url.search}`,
    {
      method: request.method,
      headers: request.headers,
      body: hasBody ? await request.arrayBuffer() : undefined,
      signal: request.signal,
    },
    environment,
  );
}

export function createApiClient(environment?: HttpEnvironment) {
  return createClient<paths>({
    baseUrl: environment?.location.origin ?? window.location.origin,
    fetch: (request) => sendThroughApiFetch(request, environment),
  });
}

export type ApiClient = ReturnType<typeof createApiClient>;

let defaultClient: ApiClient | undefined;

// Built on first use: createApiClient reads window.location, which importing
// this module must not need.
export function getApiClient(): ApiClient {
  defaultClient ??= createApiClient();
  return defaultClient;
}
