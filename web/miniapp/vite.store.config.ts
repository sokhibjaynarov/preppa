import { fileURLToPath } from 'node:url'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'
import { onlyUsedTexts } from './scripts/onlyUsedTexts.ts'

/**
 * The cooks' public sites (21-qadam, src/store): one script and one stylesheet under fixed names, because the API writes the
 * page that loads them (src/Api/Store/StorePage.cs). Built after the Mini App, out of the same sources.
 */
export default defineConfig({
  plugins: [react(), tailwindcss(), onlyUsedTexts('src/store/main.tsx', ['code_'])],
  resolve: {
    // The shared texts ask Telegram for the user's language. A site is no Mini App: without this line it carries the SDK.
    alias: [{ find: /^.*\/auth\/launchParams\.ts$/, replacement: fileURLToPath(new URL('src/store/noTelegram.ts', import.meta.url)) }],
  },
  publicDir: false,
  build: {
    outDir: 'dist-store',
    cssCodeSplit: false,
    rolldownOptions: {
      input: 'src/store/main.tsx',
      output: { entryFileNames: 'store.js', assetFileNames: 'store[extname]' },
    },
  },
})
