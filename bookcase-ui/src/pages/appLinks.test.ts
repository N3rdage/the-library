import { describe, expect, it } from 'vitest';
import { appHref, legacyHref } from './appLinks';

describe('appHref', () => {
  it('puts a path under the app base, with or without a leading slash', () => {
    expect(appHref('books/7')).toBe(`${import.meta.env.BASE_URL}books/7`);
    expect(appHref('/books/7')).toBe(`${import.meta.env.BASE_URL}books/7`);
  });
});

describe('legacyHref', () => {
  it('puts a Blazor path under /legacy/, with or without a leading slash', () => {
    expect(legacyHref('/')).toBe('/legacy/');
    expect(legacyHref('/series/4')).toBe('/legacy/series/4');
    expect(legacyHref('series/4')).toBe('/legacy/series/4');
  });
});
