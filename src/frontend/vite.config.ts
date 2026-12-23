import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// The browser only ever calls relative /api paths. In development and preview, Vite forwards them to the backend.
const apiProxy = {
  '/api': { target: process.env.NEXUS_API_URL ?? 'http://localhost:5012' },
};

export default defineConfig({
  plugins: [react()],
  server: { proxy: apiProxy },
  preview: { proxy: apiProxy },
  test: {
    // The end-to-end tests in e2e/ are Playwright tests, run with npm run e2e.
    include: ['src/**/*.test.{ts,tsx}'],
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    // Some journeys through the whole application, with accessibility rules, take seconds on a busy machine.
    testTimeout: 20_000,
    restoreMocks: true,
    unstubGlobals: true,
  },
});
