import { defineConfig } from '@playwright/test'

// Runs against the built Mini App (`npm run build` first); it does not build. The API is mocked in the browser
// (e2e/layout.e2e.ts), so no backend is needed. `npx playwright install --with-deps chromium webkit` once.
//
// WebKit is the closest engine to Telegram on iOS that CI can run. Playwright's WebKit does not reproduce iOS's
// intrinsic width of native date/time inputs, so these tests check what any engine can: the layout contract
// (no field outside its card, no two fields on top of each other, no horizontal scroll) at 390 and 360 px.
const port = 4173
const baseURL = `http://127.0.0.1:${port}`

export default defineConfig({
  testDir: './e2e',
  testMatch: '**/*.e2e.ts',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['github']] : 'list',
  use: { baseURL, hasTouch: true, locale: 'uz-UZ', timezoneId: 'Asia/Tashkent' },
  projects: [
    { name: 'chromium', use: { browserName: 'chromium' } },
    { name: 'webkit', use: { browserName: 'webkit' } },
  ],
  webServer: {
    command: `npm run preview -- --port ${port} --host 127.0.0.1 --strictPort`,
    url: baseURL,
    reuseExistingServer: !process.env.CI,
    timeout: 60_000,
  },
})
