import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: './tests',
  testMatch: '*.spec.ts',
  fullyParallel: false,
  workers: 1,
  timeout: 45_000,
  use: { baseURL: 'http://127.0.0.1:15173', trace: 'off', screenshot: 'only-on-failure' },
  webServer: [
    {
      command: 'dotnet run --project tests/BackendHost/BackendHost.csproj --disable-build-servers -p:BuildInParallel=false',
      url: 'http://localhost:15001/health/ready', timeout: 120_000, reuseExistingServer: false,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 15_000 },
    },
    {
      command: 'npm run dev -- --port 15173', url: 'http://127.0.0.1:15173', reuseExistingServer: false,
      env: { API_PROXY_TARGET: 'http://localhost:15001' },
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5000 },
    },
  ],
})
