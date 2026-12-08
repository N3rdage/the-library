// The one fetch wrapper every call to the server goes through (ADR section 4).
//
// Easy Auth answers an expired session with a 302 to Entra, which fetch cannot
// follow usefully. Sending X-Requested-With: XMLHttpRequest makes it answer 401
// instead; a response that was redirected all the same is treated as signed
// out too. On a signed-out answer the wrapper calls GET /.auth/refresh once,
// retries the original request once if that worked, and otherwise sends the
// whole window to the Entra sign-in with a same-origin return path.

export const requestedWithHeader = 'X-Requested-With';
export const requestedWithValue = 'XMLHttpRequest';
export const refreshPath = '/.auth/refresh';
export const loginPath = '/.auth/login/aad';
export const fallbackReturnPath = import.meta.env.BASE_URL;

export interface BrowserLocation {
  origin: string;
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

// Parses a path the way a browser would and returns the URL only when it stays
// on this origin. It must start with a slash, so relative paths and absolute
// URLs are refused; the parse then catches what a string check cannot, such as
// a tab or newline the URL parser strips, or a backslash it reads as a slash,
// either of which can turn a path into another host.
export function sameOriginUrl(path: string, origin: string): URL | null {
  if (!path.startsWith('/')) {
    return null;
  }
  try {
    const url = new URL(path, origin);
    return url.origin === origin ? url : null;
  } catch {
    return null;
  }
}

// The sign-in return target is the parsed URL's path, query and hash, so no
// character the parser strips can reach the redirect. Dot segments resolve
// during the parse ("/.//host/" becomes "//host/"), so the rebuilt target is
// checked again and falls back to the app's base unless it too stays on this origin.
export function loginUrl(
  location: Pick<BrowserLocation, 'origin' | 'pathname' | 'search' | 'hash'>,
): string {
  const current = sameOriginUrl(`${location.pathname}${location.search}${location.hash}`, location.origin);
  const rebuilt = current ? `${current.pathname}${current.search}${current.hash}` : null;
  const target = rebuilt && sameOriginUrl(rebuilt, location.origin) ? rebuilt : fallbackReturnPath;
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
  const url = sameOriginUrl(path, environment.location.origin);
  if (!url) {
    throw new Error(`apiFetch only calls paths on this origin, not "${path}".`);
  }
  // The retry below sends the same body again, and a stream can be read only once.
  if (init.body instanceof ReadableStream) {
    throw new Error('apiFetch cannot send a stream body, because a retry would need to read it twice.');
  }

  const request = withRequestedWith(init);
  const response = await environment.fetch(url.href, request);
  if (!isSignedOut(response)) {
    return response;
  }

  const refreshed = await environment.fetch(refreshPath, withRequestedWith({ method: 'GET' }));
  if (refreshed.ok && !isSignedOut(refreshed)) {
    const retried = await environment.fetch(url.href, request);
    if (!isSignedOut(retried)) {
      return retried;
    }
  }

  environment.location.assign(loginUrl(environment.location));
  throw new SignedOutError();
}
