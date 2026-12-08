// A path inside this app (under its base, /app/), for a plain link that
// stays in the app where no router is to hand.
export function appHref(path: string): string {
  return `${import.meta.env.BASE_URL}${path.replace(/^\//, '')}`;
}

// A path in the Blazor app, for a full-page link out of this one. This is the
// single place the Blazor app's base lives: the Blazor app is served from the
// site root, so the path is returned unchanged.
export function legacyHref(path: string): string {
  return path;
}
