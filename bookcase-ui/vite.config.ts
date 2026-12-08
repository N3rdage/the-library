/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import { VitePWA } from 'vite-plugin-pwa';

// Kestrel's dev URL: the "http" profile in BookTracker.Web/Properties/launchSettings.json.
const kestrel = 'http://localhost:5030';

export default defineConfig(({ mode }) => ({
  base: '/app/',
  build: {
    outDir: '../BookTracker.Web/wwwroot/app',
    emptyOutDir: true,
  },
  server: {
    proxy: {
      '/api': { target: kestrel, changeOrigin: false },
      '/.auth': { target: kestrel, changeOrigin: false },
    },
  },
  plugins: [
    vue(),
    ...(mode === 'test'
      ? []
      : [
          VitePWA({
            // The registration goes in a file of its own (registerSW.js), not an
            // inline script, so the CSP needs no 'unsafe-inline' in script-src.
            injectRegister: 'script',
            registerType: 'autoUpdate',
            // The manifest sits behind Easy Auth: the link must send the cookie.
            useCredentials: true,
            scope: '/app/',
            base: '/app/',
            workbox: {
              globPatterns: ['**/*.{js,css,html,svg,png,ico,woff2}'],
              navigateFallback: '/app/index.html',
              navigateFallbackAllowlist: [/^\/app\//],
            },
            manifest: {
              id: '/app/',
              // The name differs from the Blazor app's "Bookcase" so the two
              // installs can be told apart side by side on a home screen.
              name: 'Bookcase (new)',
              short_name: 'Bookcase new',
              description: 'Your library, on your phone and in the shop.',
              start_url: '/app/',
              scope: '/app/',
              display: 'standalone',
              background_color: '#FAF6EC',
              // Brand purple: the PWA's brand mark colour (docs/STYLE-GUIDE.md).
              theme_color: '#6750A4',
              // The same icons as the Blazor manifest.
              icons: [
                { src: '/icons/icon.svg', sizes: 'any', type: 'image/svg+xml', purpose: 'any' },
                { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
                { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
                { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
              ],
            },
          }),
        ]),
  ],
  test: {
    environment: 'jsdom',
    // Vitest blanks CSS imports. A `?raw` import is let through so a test can
    // read a stylesheet's text; plain imports stay blank, so no styles reach jsdom.
    css: { include: [/\.css\?raw$/] },
    server: {
      deps: {
        inline: ['vuetify'],
      },
    },
  },
}));
