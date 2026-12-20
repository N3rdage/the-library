import { describe, expect, it } from 'vitest';
import { cssCustomProperties } from './tokens';
import { bookcaseTheme } from './vuetify';

describe('tokens', () => {
  it('exposes the palette, spacing, radius and font as CSS custom properties', () => {
    const properties = cssCustomProperties();

    expect(properties['--bc-color-leather']).toBe('#6B2737');
    expect(properties['--bc-color-aged-parchment']).toBe('#F2EADB');
    expect(properties['--bc-space-12']).toBe('12px');
    expect(properties['--bc-radius']).toBe('8px');
    expect(properties['--bc-page-width']).toBe('1280px');
    expect(properties['--bc-cover-height']).toBe('56px');
    expect(properties['--bc-image-thumb']).toBe('88px');
    expect(properties['--bc-font-family']).toBe('Roboto, Helvetica, Arial, sans-serif');
  });

  it('builds the Vuetify theme from the web palette of BookTrackerTheme.cs', () => {
    expect(bookcaseTheme.colors).toMatchObject({
      primary: '#6B2737',
      secondary: '#B1833E',
      background: '#FAF6EC',
      surface: '#F2EADB',
      appbar: '#3E2723',
      error: '#9B3B2E',
    });
  });
});
