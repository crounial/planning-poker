import { defineConfig, devices } from '@playwright/test';

/**
 * End-to-end tests drive the real app: the Angular dev server (4200) in front of the API (5080), which needs SQL
 * Server. Start the database and apply the migrations first (see the README, "End-to-end tests"). Playwright
 * starts the API and the dev server itself, or reuses ones that are already running on those ports.
 *
 * E2E_CHROME_PATH  use this browser instead of the one `npx playwright install chromium` downloads.
 * E2E_SHOTS_DIR    also save screenshots of the voting flow into this folder.
 */
const chromePath = process.env['E2E_CHROME_PATH'];

export default defineConfig({
  testDir: './e2e',
  testMatch: '**/*.e2e.ts',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: !!process.env['CI'],
  reporter: [['list']],
  timeout: 60_000,
  expect: { timeout: 10_000 },
  use: {
    baseURL: 'http://localhost:4200',
    trace: 'retain-on-failure',
    ...devices['Desktop Chrome'],
    launchOptions: chromePath ? { executablePath: chromePath } : {},
  },
  outputDir: './test-results',
  webServer: [
    {
      command: 'dotnet run --project ../src/PlanningPoker.Api --launch-profile http',
      url: 'http://localhost:5080/api/health',
      reuseExistingServer: true,
      timeout: 180_000,
      // Every test is the same "client" (localhost) and creates rooms quickly, so relax the per-client limits
      // that protect a real deployment. An API you started yourself keeps its own (default) limits.
      env: {
        Security__RateLimits__CreateRoomsPerMinute: '1000',
        Security__RateLimits__RequestsPerMinute: '100000',
      },
      stdout: 'ignore',
      stderr: 'pipe',
    },
    {
      command: 'npm start',
      url: 'http://localhost:4200',
      reuseExistingServer: true,
      timeout: 180_000,
    },
  ],
});
