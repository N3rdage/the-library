import { describe, expect, it } from 'vitest';
import { helpConcepts, helpSurfaces } from './help';
import { routes } from '../router';

describe('help content', () => {
  it('has the 17 surfaces and 10 concepts', () => {
    expect(helpSurfaces).toHaveLength(17);
    expect(helpConcepts.map((c) => c.term)).toEqual([
      'Book', 'Work', 'Edition', 'Copy', 'Series and Collection', 'Author and pen name', 'Genre', 'Tag', 'Wishlist', 'Loan',
    ]);
  });

  it('points every surface at a route that exists', () => {
    const names = routes.map((r) => r.name);
    for (const surface of helpSurfaces) expect(names).toContain(surface.route);
  });

  it('gives every surface a manual anchor', () => {
    for (const surface of helpSurfaces) expect(surface.manualId).toMatch(/^[a-z-]+$/);
  });
});
