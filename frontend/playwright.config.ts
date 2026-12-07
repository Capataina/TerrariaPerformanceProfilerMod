import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  timeout: 20_000,
  use: {
    baseURL: process.env.PP_E2E_URL ?? 'http://127.0.0.1:4173',
    headless: true,
  },
  webServer: process.env.PP_E2E_URL
    ? undefined
    : {
        command: 'pnpm vite --host 127.0.0.1 --port 4173',
        port: 4173,
        reuseExistingServer: true,
        timeout: 15_000,
      },
});
