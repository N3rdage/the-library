// A path inside this app (under its base, /app/), for a plain link that
// stays in the app where no router is to hand.
export function appHref(path: string): string {
  return `${import.meta.env.BASE_URL}${path.replace(/^\//, '')}`;
}
