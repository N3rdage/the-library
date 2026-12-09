import { describe, expect, it } from 'vitest';
import indexHtml from '../index.html?raw';
import viteConfig from '../vite.config.ts?raw';

// The icons are addressed at the site root (/icons/...), where Easy Auth leaves
// them public; the files these addresses name live in public/icons/.
const publicIcons = Object.keys(import.meta.glob('../public/icons/*', { query: '?url' })).map((path) =>
  path.replace('../public', ''),
);

const manifestIcons = [...viteConfig.matchAll(/src: '([^']+)'/g)].map((match) => match[1]);
const linkedIcons = [...indexHtml.matchAll(/<link rel="[^"]*icon[^"]*" href="(\/icons\/[^"]+)"/g)].map(
  (match) => match[1],
);

describe('icons', () => {
  it('has the four icon files in public/icons', () => {
    expect([...publicIcons].sort()).toEqual([
      '/icons/apple-touch-icon.png',
      '/icons/icon-192.png',
      '/icons/icon-512.png',
      '/icons/icon.svg',
    ]);
  });

  it('names a file in public/icons for every icon in the PWA manifest', () => {
    expect(manifestIcons).toHaveLength(4);
    for (const src of manifestIcons) {
      expect(publicIcons).toContain(src);
    }
  });

  it('names a file in public/icons for every icon link in index.html', () => {
    expect(linkedIcons).toEqual(['/icons/apple-touch-icon.png']);
    for (const href of linkedIcons) {
      expect(publicIcons).toContain(href);
    }
  });
});
