import { defineConfig, devices } from '@playwright/test'

/*
 * End-to-end tests: a real browser against the Vite dev server and the local API.
 *
 * Before `npm run test:e2e`:
 * - Postgres from compose.yaml is up (fleetsync_dev, seeded).
 * - The API runs on :5215 against that database with Drafts:Enabled=true and a raised auth rate limit
 *   (Auth__RateLimiting__PermitLimit=10000): every page load refreshes the session, and the default
 *   10 requests a minute would fail the run.
 * - E2E_PASSWORD holds the dev test accounts' password (Auth:DevTestAccounts:Password in user-secrets).
 * Point the tests (and the dev proxy) at another API with API_PROXY_TARGET.
 */
const webPort = 5174

export default defineConfig({
  testDir: './e2e',
  globalSetup: './e2e/global-setup.ts',
  // One at a time: every test signs in with the same four dev accounts, so parallel tests change each
  // other's unread counts and sessions.
  workers: 1,
  forbidOnly: !!process.env.CI,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    ...devices['Desktop Chrome'],
    // Full Chromium in headless mode, so `npx playwright install chromium --no-shell` is the only download.
    channel: 'chromium',
    baseURL: `http://localhost:${webPort}`,
    // The design is 1440 wide; the chat's People panel only shows from 1280.
    viewport: { width: 1440, height: 900 },
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  webServer: {
    // Its own port, never reused: a dev server already running might proxy to another API.
    command: `npm run dev -- --port ${webPort} --strictPort`,
    url: `http://localhost:${webPort}`,
    reuseExistingServer: false,
  },
})
