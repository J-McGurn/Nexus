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
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    css: false,
    restoreMocks: true,
    unstubGlobals: true,
  },
});
