// The one fetch wrapper every call to the server goes through (ADR section 4).
//
// Easy Auth answers an expired session with a 302 to Entra, which fetch cannot
// follow usefully. Sending X-Requested-With: XMLHttpRequest makes it answer 401
// instead; a response that was redirected all the same is treated as signed
// out too. On a signed-out answer the wrapper tries POST /.auth/refresh once,
// retries the original request once if that worked, and otherwise sends the
// whole window to the Entra sign-in with a same-origin return path.

export const requestedWithHeader = 'X-Requested-With';
export const requestedWithValue = 'XMLHttpRequest';
export const refreshPath = '/.auth/refresh';
export const loginPath = '/.auth/login/aad';
export const fallbackReturnPath = '/app/';

export interface BrowserLocation {
  pathname: string;
  search: string;
  hash: string;
  assign(url: string): void;
}

export interface HttpEnvironment {
  fetch: typeof fetch;
  location: BrowserLocation;
}

export class SignedOutError extends Error {
  constructor() {
    super('Signed out: sending the window to sign in.');
    this.name = 'SignedOutError';
  }
}

const browserEnvironment = (): HttpEnvironment => ({
  fetch: (input, init) => window.fetch(input, init),
  location: window.location,
});

export function isSignedOut(response: Response): boolean {
  return response.status === 401 || response.redirected;
}

// Only a path on this origin: one leading slash, and not "//" or "/\", which a
// browser reads as another host.
export function isSameOriginPath(path: string): boolean {
  return path.startsWith('/') && !path.startsWith('//') && !path.startsWith('/\\');
}

export function loginUrl(location: Pick<BrowserLocation, 'pathname' | 'search' | 'hash'>): string {
  const current = `${location.pathname}${location.search}${location.hash}`;
  const target = isSameOriginPath(current) ? current : fallbackReturnPath;
  return `${loginPath}?post_login_redirect_uri=${encodeURIComponent(target)}`;
}

function withRequestedWith(init: RequestInit): RequestInit {
  const headers = new Headers(init.headers);
  headers.set(requestedWithHeader, requestedWithValue);
  return { ...init, headers, credentials: 'same-origin' };
}

export async function apiFetch(
  path: string,
  init: RequestInit = {},
  environment: HttpEnvironment = browserEnvironment(),
): Promise<Response> {
  if (!isSameOriginPath(path)) {
    throw new Error(`apiFetch only calls paths on this origin, not "${path}".`);
  }

  const request = withRequestedWith(init);
  const response = await environment.fetch(path, request);
  if (!isSignedOut(response)) {
    return response;
  }

  const refreshed = await environment.fetch(refreshPath, withRequestedWith({ method: 'POST' }));
  if (refreshed.ok && !isSignedOut(refreshed)) {
    const retried = await environment.fetch(path, request);
    if (!isSignedOut(retried)) {
      return retried;
    }
  }

  environment.location.assign(loginUrl(environment.location));
  throw new SignedOutError();
}
