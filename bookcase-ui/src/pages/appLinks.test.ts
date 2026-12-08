import { describe, expect, it } from 'vitest';
import { appHref, legacyHref } from './appLinks';

describe('appHref', () => {
  it('puts a path under the app base, with or without a leading slash', () => {
    expect(appHref('books/7')).toBe(`${import.meta.env.BASE_URL}books/7`);
    expect(appHref('/books/7')).toBe(`${import.meta.env.BASE_URL}books/7`);
  });
});

describe('legacyHref', () => {
  it('returns a Blazor path unchanged, as the Blazor app is served from the site root', () => {
    expect(legacyHref('/')).toBe('/');
    expect(legacyHref('/series/4')).toBe('/series/4');
  });
});
