import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: './scripts',
  testMatch: 'qa-matrix.spec.ts',
  fullyParallel: false,
  workers: 1,
  timeout: 180_000,
  use: {
    baseURL: 'http://127.0.0.1:15173',
    trace: 'off',
    video: process.env.QA_VIDEO === '1' ? { mode: 'on', size: { width: 1440, height: 900 } } : 'off',
  },
  webServer: [
    {
      command: 'dotnet tests/BackendHost/bin/Debug/net10.0/BackendHost.dll',
      url: 'http://localhost:15001/health/ready',
      timeout: 120_000,
      reuseExistingServer: false,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 15_000 },
    },
    {
      command: 'npm run dev -- --port 15173',
      url: 'http://127.0.0.1:15173',
      reuseExistingServer: false,
      env: { API_PROXY_TARGET: 'http://localhost:15001' },
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5000 },
    },
  ],
})
