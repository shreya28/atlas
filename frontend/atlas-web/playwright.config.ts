import { defineConfig, devices } from '@playwright/test'

/**
 * E2E against the production build served by `vite preview`, with /api proxied to the API
 * (ATLAS_API_URL, default http://localhost:5080). Tests that need the API skip with a reason if it's down.
 * With ATLAS_SITE they run against that address instead, such as the production setup on this computer.
 */
const site = process.env.ATLAS_SITE

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: site ?? 'http://localhost:4173',
    // The production setup makes its own certificate for localhost.
    ignoreHTTPSErrors: !!site,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
    { name: 'laptop', use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 800 } } },
    { name: 'tablet', use: { ...devices['Desktop Chrome'], viewport: { width: 820, height: 1180 }, hasTouch: true } },
    { name: 'mobile', use: { ...devices['Pixel 7'] } },
  ],
  webServer: site ? undefined : {
    command: 'npm run build && npm run preview -- --port 4173 --strictPort',
    url: 'http://localhost:4173',
    reuseExistingServer: !process.env.CI,
    timeout: 180_000,
  },
})
