import { defineConfig, devices } from '@playwright/test'

// Runs against the built site (`npm run build` first); it does not build.
// The tests compare CTA links with PUBLIC_PLATFORM_BOT_USERNAME and canonical/hreflang/og:image
// with PUBLIC_SITE_URL, so export the same values for the build and the test run
// (e.g. oshpazim_test_bot and https://oshpazim.example).
const port = 4321
const baseURL = `http://127.0.0.1:${port}`

export default defineConfig({
  testDir: './tests',
  testMatch: '**/*.spec.ts',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['github']] : 'list',
  use: { baseURL },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: {
    command: `npm run preview -- --port ${port} --host 127.0.0.1`,
    url: baseURL,
    reuseExistingServer: !process.env.CI,
    timeout: 60_000,
  },
})
