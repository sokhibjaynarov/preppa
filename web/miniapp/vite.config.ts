/// <reference types="vitest/config" />
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import { shareTextKeys } from './scripts/shareTextKeys.ts'

export default defineConfig({
  plugins: [react(), tailwindcss(), shareTextKeys()],
  build: {
    // scripts/bundle-size.mjs reads it: the entry chunk and its static imports must not contain MapLibre.
    manifest: true,
    // The map chunk is ~1 MB before gzip (264 KB after); bundle-size.mjs enforces the real limits.
    chunkSizeWarningLimit: 1100,
    rolldownOptions: {
      output: {
        // MapLibre GL JS gets its own lazy chunk (≤ 300 KB gzip), loaded only by src/map/loadMap.ts.
        codeSplitting: { groups: [{ name: 'map', test: /node_modules[\\/]maplibre-gl[\\/]/ }] },
        // Keep `@license` banners: MapLibre's BSD-3-Clause asks for its notice in the distributed code.
        comments: { legal: true },
      },
    },
  },
  server: {
    // Dev access through `cloudflared tunnel` (Telegram opens the Mini App by a public URL).
    allowedHosts: ['.trycloudflare.com'],
    proxy: { '/api': 'http://localhost:8080' },
  },
  test: {
    environment: 'happy-dom',
    setupFiles: ['./src/test/setup.ts'],
  },
})
