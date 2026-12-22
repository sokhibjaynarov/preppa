/// <reference types="vitest/config" />
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

export default defineConfig({
  plugins: [react()],
  // scripts/bundle-size.mjs reads which chunks load with the first screen.
  build: { manifest: true },
  server: {
    // Dev access through `cloudflared tunnel` (the Telegram widget needs a real domain).
    allowedHosts: ['.trycloudflare.com'],
    proxy: { '/api': 'http://localhost:8080' },
  },
  test: {
    environment: 'happy-dom',
    environmentOptions: {
      happyDOM: { settings: { disableJavaScriptFileLoading: true, handleDisabledFileLoadingAsSuccess: true } },
    },
    setupFiles: ['./src/test/setup.ts'],
    // Whole-app tests wait for lazy page modules; a loaded machine needs more than 5 s.
    testTimeout: 15_000,
  },
})
