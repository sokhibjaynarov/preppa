// @ts-check
import { defineConfig } from 'astro/config';

// https://astro.build/config
export default defineConfig({
  // One static page: inline its CSS so the first paint needs no extra request.
  build: { inlineStylesheets: 'always' },
});
