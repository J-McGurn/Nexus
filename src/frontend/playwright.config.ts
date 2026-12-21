import { defineConfig } from '@playwright/test';

const port = 4179;

/**
 * End-to-end tests run against the production build of the frontend, served by `vite preview`, in
 * the installed Google Chrome, so no browser download is needed. The API is stubbed at the network
 * level (see e2e/support.ts), so the backend and the database are not required. The tests that use the real API
 * and database are run by playwright.integration.config.ts.
 */
export default defineConfig({
  testDir: './e2e',
  // The journeys that use the real API and database have their own configuration (playwright.integration.config.ts).
  testIgnore: /integration\//,
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: [['list']],
  use: {
    baseURL: `http://localhost:${port}`,
    browserName: 'chromium',
    channel: 'chrome',
    // Colour changes are instant, so tests read final colours rather than values mid-transition.
    reducedMotion: 'reduce',
    trace: 'retain-on-failure',
  },
  webServer: {
    command: `npm run build && npm run preview -- --port ${port} --strictPort`,
    url: `http://localhost:${port}`,
    reuseExistingServer: false,
    timeout: 180_000,
  },
});
