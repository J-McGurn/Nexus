import { defineConfig } from '@playwright/test';

/**
 * The journeys that use the real API, the real frontend build and a real PostgreSQL database, with nothing stubbed.
 * They run only when NEXUS_E2E_CONNECTION names an isolated database. It must be called `nexus_e2e`: the
 * configuration refuses any other name, so these tests can never be pointed at the development database.
 *
 *   NEXUS_E2E_CONNECTION="Host=localhost;Port=5433;Database=nexus_e2e;Username=...;Password=..."
 *   npm run e2e:integration
 *
 * The migrations are applied to that database before the tests start (global setup). The API runs on port 5013 in
 * the Development environment, with registration enabled and the rate limits raised so that repeated sign-ins do
 * not trip them, and the frontend is served from the production build on port 4180, which proxies /api to it. The
 * frontend listens on the loopback address, which makes 127.0.0.1 and localhost two different sites, so that the
 * SameSite test can follow a link from one to the other.
 */
const connection = process.env.NEXUS_E2E_CONNECTION;
if (!connection) {
  throw new Error(
    'NEXUS_E2E_CONNECTION is not set. It must be a connection string for an isolated database called nexus_e2e. See docs/operations/frontend-development.md.',
  );
}
const database = /(?:^|;)\s*(?:Database|Initial Catalog)\s*=\s*([^;]+)/i
  .exec(connection)?.[1]
  ?.trim();
if (database !== 'nexus_e2e') {
  throw new Error(
    `Refusing to run: NEXUS_E2E_CONNECTION must name the database "nexus_e2e", but it names "${database ?? '(none)'}".`,
  );
}

const apiPort = 5013;
const webPort = 4180;

export default defineConfig({
  testDir: './e2e/integration',
  globalSetup: './e2e/integration/globalSetup.ts',
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: `http://localhost:${webPort}`,
    browserName: 'chromium',
    channel: 'chrome',
    reducedMotion: 'reduce',
    trace: 'retain-on-failure',
  },
  webServer: [
    {
      command: 'dotnet run --project ../backend/Nexus.Api --no-launch-profile',
      url: `http://localhost:${apiPort}/api/v1/health`,
      reuseExistingServer: false,
      timeout: 180_000,
      env: {
        ...(process.env as Record<string, string>),
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: `http://localhost:${apiPort}`,
        ConnectionStrings__Nexus: connection,
        Registration__Enabled: 'true',
        RateLimiting__SignIn__PermitLimit: '10000',
        RateLimiting__Registration__PermitLimit: '10000',
      },
    },
    {
      command: `npm run build && npm run preview -- --port ${webPort} --strictPort --host 127.0.0.1`,
      url: `http://localhost:${webPort}`,
      reuseExistingServer: false,
      timeout: 180_000,
      env: {
        ...(process.env as Record<string, string>),
        NEXUS_API_URL: `http://localhost:${apiPort}`,
      },
    },
  ],
});
