/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';
import { VitePWA } from 'vite-plugin-pwa';

// Kestrel's dev URL: the "http" profile in BookTracker.Web/Properties/launchSettings.json.
const kestrel = 'http://localhost:5030';

export default defineConfig(({ mode }) => ({
  base: '/',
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
            scope: '/',
            base: '/',
            workbox: {
              globPatterns: ['**/*.{js,css,html,svg,png,ico,woff2}'],
              navigateFallback: '/index.html',
              // The server's own paths and the Blazor app under /legacy/ are never Vue pages.
              navigateFallbackDenylist: [/^\/api(\/|$)/, /^\/\.auth(\/|$)/, /^\/legacy(\/|$)/, /^\/openapi(\/|$)/, /^\/warmup(\/|$)/],
            },
            manifest: {
              id: '/',
              // The name differs from the Blazor app's "Bookcase (legacy)" so the
              // two installs can be told apart side by side on a home screen.
              name: 'Bookcase',
              short_name: 'Bookcase',
              description: 'Your library, on your phone and in the shop.',
              start_url: '/',
              scope: '/',
              display: 'standalone',
              background_color: '#FAF6EC',
              // Brand purple: the PWA's brand mark colour (docs/STYLE-GUIDE.md).
              theme_color: '#6750A4',
              // public/icons/, copied into the build and served at /icons/.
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
    setupFiles: ['./src/test-setup.ts'],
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
