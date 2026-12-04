import { defineConfig, devices } from '@playwright/test';
import { generateKeyPairSync } from 'node:crypto';

/**
 * End-to-end tests drive the real app: the Angular dev server (4200) in front of the API (5080), which needs SQL
 * Server. Start the database and apply the migrations first (see the README, "End-to-end tests"). Playwright
 * starts the API and the dev server itself, or reuses ones that are already running on those ports.
 *
 * E2E_CHROME_PATH  use this browser instead of the one `npx playwright install chromium` downloads.
 * E2E_SHOTS_DIR    also save screenshots of the voting flow into this folder.
 *
 * The API Playwright starts is pointed at the fake GitHub (never at github.com), with GitHub sign-in switched on.
 * An API you started yourself keeps its own settings; the GitHub specs say so if it is not the fake one.
 */
const chromePath = process.env['E2E_CHROME_PATH'];

// A fake GitHub stands in for github.com (see e2e/fake-github/server.mjs). Everything it needs is made up for this
// run: a new RSA key pair (the private half goes to the API as its "GitHub App key", the public half to the fake
// so it can check the app's tokens) and obviously fake client credentials. The values are set on this process so
// the test workers, which load this file again, see the same ones.
if (!process.env['E2E_FAKE_GITHUB_PRIVATE_KEY']) {
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  process.env['E2E_FAKE_GITHUB_PRIVATE_KEY'] = privateKey
    .export({ type: 'pkcs8', format: 'pem' })
    .toString();
  process.env['E2E_FAKE_GITHUB_PUBLIC_KEY'] = publicKey
    .export({ type: 'spki', format: 'pem' })
    .toString();
}
const fakeGitHub = 'http://127.0.0.1:5090';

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
      command: 'node e2e/fake-github/server.mjs',
      url: `${fakeGitHub}/__control/health`,
      reuseExistingServer: true,
      timeout: 30_000,
      env: {
        FAKE_GITHUB_PUBLIC_KEY: process.env['E2E_FAKE_GITHUB_PUBLIC_KEY'] ?? '',
      },
      stdout: 'pipe',
      stderr: 'pipe',
    },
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
        Security__RateLimits__GitHubFetchesPerUserPerMinute: '1000',
        Security__RateLimits__GitHubFetchesPerUserPerHour: '100000',
        Security__RateLimits__SignInRequestsPerMinute: '100000',
        GitHub__Organization: 'fake-org',
        GitHub__ClientId: 'fake-client-id',
        GitHub__ClientSecret: 'fake-client-secret',
        GitHub__PrivateKey: process.env['E2E_FAKE_GITHUB_PRIVATE_KEY'] ?? '',
        GitHub__AuthorizeEndpoint: `${fakeGitHub}/login/oauth/authorize`,
        GitHub__TokenEndpoint: `${fakeGitHub}/login/oauth/access_token`,
        GitHub__ApiBaseUrl: `${fakeGitHub}/`,
        GitHub__AllowCustomEndpoints: 'true',
        // Re-check membership every 2 seconds instead of every 15 minutes, so a removal shows up quickly.
        GitHub__ReCheckInterval: '00:00:02',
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
