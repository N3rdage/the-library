import { describe, expect, it } from 'vitest';
import { mount } from '@vue/test-utils';
import HomeHeroArt from './HomeHeroArt.vue';
import { palette } from '../theme/tokens';

describe('HomeHeroArt', () => {
  it('is a labelled image whose gradients carry the home-hero prefix', () => {
    const art = mount(HomeHeroArt);

    const svg = art.get('svg');
    expect(svg.attributes('role')).toBe('img');
    expect(svg.attributes('aria-label')).toBeTruthy();
    const ids = art.findAll('[id]').map((el) => el.attributes('id'));
    expect(ids.length).toBeGreaterThan(0);
    expect(ids.every((id) => id?.startsWith('home-hero-'))).toBe(true);
  });

  it('paints its parts from the palette', () => {
    const art = mount(HomeHeroArt);

    const fills = art.findAll('[fill]').map((el) => el.attributes('fill')?.toUpperCase());
    expect(fills).toContain(palette.leather);
    expect(fills).toContain(palette.brass);
  });
});
